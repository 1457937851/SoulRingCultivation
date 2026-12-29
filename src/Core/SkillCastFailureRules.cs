using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 施放失败原因（G14④ 统一施放失败反馈）：闭集枚举，覆盖玩家最常撞到的几种「技能没放出来」。
    /// 只描述**失败语义**，不携带任何文本/UI 依赖；文本单源在 <see cref="SkillCastFailureRules.Describe"/>。
    /// </summary>
    public enum SkillCastFailure
    {
        /// <summary>超距：目标/瞄准点在施法范围外。</summary>
        OutOfRange = 0,
        /// <summary>魂力不足。</summary>
        NoSpirit = 1,
        /// <summary>技能冷却中。</summary>
        OnCooldown = 2,
        /// <summary>没有合法目标（瞄准方向无目标 / 选区为空）。</summary>
        NoTarget = 3,
        /// <summary>去路被地形、墙体或生物挡住（安全止步）。</summary>
        Blocked = 4,
        /// <summary>目标区域尚未探索（G2：施法者视角未探索，禁止传送）。</summary>
        Unexplored = 5,
        /// <summary>已经在原地（位移距离解算为 0）。</summary>
        AlreadyThere = 6,
        /// <summary>骑乘 / 附着（船、牵引物）状态下无法位移。</summary>
        Attached = 7,
        /// <summary>施法者不可行动（死亡 / 倒地）。</summary>
        CasterUnavailable = 8,
        /// <summary>技能参数非法（枚举取值、距离语义写错等）。</summary>
        InvalidParam = 9,
        /// <summary>服务器权威拒绝（位移落点未通过审批；归 13/14 单注入审批器后出现）。</summary>
        ServerRejected = 10,
        /// <summary>槽位没有魂技（空槽）。</summary>
        NoSkillInSlot = 11,
        /// <summary>被动魂技，无需释放。</summary>
        PassiveSkill = 12,
        /// <summary>技能数据缺失（四表缺失/解析失败/技能未注册）。</summary>
        DataMissing = 13,
        /// <summary>体力不足（M8-10 `cost_stamina` 拒绝）。</summary>
        NoStamina = 14,
        /// <summary>生命不够扣（M8-10 `cost_hp`；扣到剩 1 点就拒绝，绝不用技能把自己扣死）。</summary>
        NoHp = 15,
        /// <summary>物品弹药不足（M8-10 `cost_item`）。</summary>
        NoItem = 16,
        /// <summary>充能层数用尽（M8-10 `charges`；与冷却同口径提示）。</summary>
        NoCharge = 17,
        /// <summary>已达实体/表现预算上限（M8-14 施放前预算门；稍后再放）。</summary>
        OverBudget = 18,
        /// <summary>操作太频繁（M8-14 上行请求限速/本地写入限速；生产消费点=v3.2 第 6 步投稿 RPC 限速回执 + 写服务审计 result 字段）。</summary>
        RateLimited = 19,
        /// <summary>目标玩家已按自己的设置拒绝被传送（M8-14 G4 同意机制；仅目标端本地提示——生产消费点=传送同意审计 SkillTeleportRuntime，投稿/下架链路无此语义）。</summary>
        ConsentDeclined = 20,
        /// <summary>定义写入被治理闸拒收（M8-14 写门；生产消费点=v3.2 第 6 步写服务审计 result 字段 + 投稿 RPC 拒绝回执）。</summary>
        RegistryRejected = 21,
        /// <summary>额度不足（v3.2 第 3 步：技能分 > 玩家额度；吸收更高年份魂环可解锁，信息性拒绝）。</summary>
        SoulBudget = 22,
        /// <summary>该自定义技能不在当前服务器注册表快照内（v3.2 第 6 步 §7.1 空册/下架门禁：服务器空册、定义被下架或未同步到服务器的本地私有作品）。</summary>
        RegistryMissing = 23,
        /// <summary>
        /// 落点所在区块尚未加载 / 取不到地面高（m8-s07-meteor 片 2 的地图选点远程传送门）。
        /// 为什么必须单独一个原因：这不是「撞墙」也不是「超距」——落点在已探索地图上合法，
        /// 只是本机还没把那片区块载入内存（`ZNetScene.IsAreaReady` 不过）；玩家能做的就是靠近一点。
        /// 原版 distant 传送（`Player.TeleportTo`）自带「等区块载入」循环，本原因在同波次片 3 接入后自然变窄。
        /// </summary>
        TargetAreaNotReady = 24,
        /// <summary>
        /// 施法者在室内/地牢域，无法用地图选点传送（m8-s07-meteor 片 2.1 / 红队 S2）。
        /// 为什么是「施法者室内」而不是「跨域」：地图选点自带 y=0（原版 MapPointToWorld 口径），
        /// 而原版 `Character.InInterior` 判据就是 `y &gt; 3000` ⇒ 室内施法者 vs 落点 y=0 **必然**跳域，
        /// 「起点/落点域不一致」那道门上永远是 false（死门）。正确判据 = 施法者在室内就整条拒。
        /// </summary>
        InteriorBlocked = 25,
        /// <summary>
        /// 地图选点技没有落点就按了技能键（m8-s07-meteor 片 3）。
        /// 为什么单独一个原因：它不是「施放失败」而是「还没选点」——正确反应是**进入选点武装态**
        /// （宿主在施放链前端就拦下并 <c>MapPointPickRuntime.Arm()</c>），所以本原因只作命令/旁路路径的兑底文案。
        /// 同时它也是「写了 `destination_mode=to_marked_point` 却没有落点」那一发的**硬拒**原因：
        /// 旧行为是回退成 40m 瞄准点传送（静默错位），片 3 改为拒绝 + 退魂力不进 CD。
        /// </summary>
        NoMapPoint = 26,
        /// <summary>
        /// 背包里有魂绑件、但**没拿在手上**却要放伤害/赋能类魂技（器武魂「留包即可」波 · C 片技能粒度施法门）。
        /// 为什么必须与 <see cref="CasterUnavailable"/>（激活门那档）分开：两者的**修法不同** ——
        /// 激活门拒 = 「你根本没开武魂/没件」，玩家要做的是开魂（U 键）或找回魂绑件；
        /// 本档拒 = 「件在你背包里，只是没拿」，玩家要做的只是按一下切换把那件拿回来。
        /// `dd_caststate lastFailureRaw` 靠本码精确断因（探针打枚举名，值一旦落地就是契约，禁改）。
        /// </summary>
        NeedHeldWeapon = 27,
        /// <summary>
        /// 赋能窗口还有剩余次数时再次施放同一技能（尘拍板 2026-12-22：「没消耗完次数不准再次施放，
        /// 用完次数进 CD，CD 转好才能再次使用」）。
        /// 为什么与 <see cref="OnCooldown"/> 分开：此刻**冷却根本没在走**（纯次数型赋能施放时不写 CD），
        /// 说「技能还在冷却中」是假话；本档要告诉玩家的是「把这几次攻击打完」。
        /// 尾追加不改旧值（0-27 既有枚举身份零变化）；消费点 = SkillSystem.CastSkill 的次数型赋能施放闸门。
        /// </summary>
        EmpowerCountPending = 28
    }

    /// <summary>
    /// G14④ 统一施放失败反馈的纯规则（Core 层，零 Unity 依赖，xUnit 可直测）：
    /// ① 失败原因 → 人话文本（单源，禁止各处再各写一套）；
    /// ② 同一原因短时间内重复触发 → 节流，避免刷屏；
    /// ③ 是否需要音效提示（仅「明确被拒绝」的失败给音效，静默兜底不给）。
    /// </summary>
    public static class SkillCastFailureRules
    {
        /// <summary>同一原因重复提示的最小间隔（秒）。</summary>
        public const float DefaultThrottleSeconds = 0.6f;

        /// <summary>
        /// m8-s07-meteor 片 3.1（红队 A-3）：落点类拒绝后的**重按守卫窗口**（秒）。
        /// 为什么需要：地图选点路径的拒绝退魂力且不进冷却 ⇒ 玩家能连按；而领域终结
        /// （<c>DdFieldRuntime.TryTriggerFinisherForCaster</c>）与施法表现（<c>PlayPresentation</c>）
        /// 在 delivery **之前**就结算了，退费救不回来，于是变成「零成本刷终结/刷音效」。
        /// 1s 足够盖住人手连按节奏，又短到不会让玩家觉得「技能按不出来」。
        /// </summary>
        public const float MarkedPointRejectReguardSeconds = 1f;

        /// <summary>
        /// 是否处于「落点类拒绝」重按守卫窗口（纯函数，时间轴由调用方给）。
        /// 拆出来是为了可离线直测：窗口边界、首末次、NaN 脏时钟三条都能打中（宿主只存时间戳）。
        /// </summary>
        public static bool IsInMarkedPointRejectGuard(
            float now, float lastRejectAt, bool hasLastReject, float guardSeconds)
        {
            if (!hasLastReject) return false;
            if (float.IsNaN(now) || float.IsNaN(lastRejectAt) || float.IsNaN(guardSeconds)) return false;
            return now - lastRejectAt < guardSeconds;
        }

        /// <summary>
        /// 失败原因 → 人话后句（前面拼技能显示名与冒号）。
        /// <paramref name="detail"/> 为可选补充（例如「前方 3.2m 遇墙止步」），空则不拼。
        /// </summary>
        public static string Describe(SkillCastFailure reason, string detail)
        {
            string tail = string.IsNullOrEmpty(detail) ? "" : "（" + detail + "）";
            switch (reason)
            {
                case SkillCastFailure.OutOfRange: return "距离太远，再靠近一点" + tail;
                case SkillCastFailure.NoSpirit: return "魂力不足" + tail;
                case SkillCastFailure.OnCooldown: return "技能还在冷却中" + tail;
                case SkillCastFailure.NoTarget: return "附近没有可作用的目标" + tail;
                case SkillCastFailure.Blocked: return "前方被挡住，过不去" + tail;
                case SkillCastFailure.Unexplored: return "那里还没探索过，无法过去" + tail;
                case SkillCastFailure.AlreadyThere: return "已经在原地，用不出位移" + tail;
                case SkillCastFailure.Attached: return "骑乘或附着状态下无法位移" + tail;
                case SkillCastFailure.CasterUnavailable: return "当前状态无法施放" + tail;
                case SkillCastFailure.InvalidParam: return "技能参数有误，请回编辑器检查" + tail;
                case SkillCastFailure.ServerRejected: return "服务器拒绝了这次位移" + tail;
                case SkillCastFailure.NoSkillInSlot: return "第 " + (string.IsNullOrEmpty(detail) ? "?" : detail) + " 位没有魂技";
                case SkillCastFailure.PassiveSkill: return "被动魂技无需释放" + tail;
                case SkillCastFailure.DataMissing: return "技能数据缺失，请检查 Data/*.csv 是否完整" + tail;
                case SkillCastFailure.NoStamina: return "体力不足" + tail;
                case SkillCastFailure.NoHp: return "生命不够扣（至少留 1 点）" + tail;
                case SkillCastFailure.NoItem: return "缺少施放需要的物品" + tail;
                case SkillCastFailure.NoCharge: return "充能次数用尽，等冷却恢复" + tail;
                case SkillCastFailure.OverBudget: return "已达实体/表现预算上限，稍后再放" + tail;
                case SkillCastFailure.RateLimited: return "操作太频繁，稍后再试" + tail;
                case SkillCastFailure.ConsentDeclined: return "对方已按自己的设置拒绝被传送" + tail;
                case SkillCastFailure.RegistryRejected: return "定义写入被服务器拒绝" + tail;
                case SkillCastFailure.SoulBudget: return "额度不足" + tail;
                case SkillCastFailure.RegistryMissing: return "该技能不在当前服务器注册表，无法施放" + tail;
                case SkillCastFailure.TargetAreaNotReady: return "落点所在区域还没加载，先靠近一些再施放" + tail;
                case SkillCastFailure.InteriorBlocked: return "地牢/室内无法用地图选点传送，先出去再施放" + tail;
                case SkillCastFailure.NoMapPoint: return "还没选落点，先打开大地图中键点一下地面" + tail;
                // C 片：文案与本地化键 `skill_need_holdweapon`（Localization.cs）**逐字相同** ——
                // 施法门与激活门说的是同一件事（把武魂武器拿在手上），两个来源各存一份字面量，
                // 由 `UnarmedCastDenyWiringTests.Lock_NeedHeldWeapon...` 锁等价，漂了就红（禁只改一边）。
                case SkillCastFailure.NeedHeldWeapon: return "释放伤害/赋能类魂技需手持武魂武器（位移与辅助不受限）" + tail;
                // 次数型赋能施放闸门：次数没用完时再按本技能 —— 玩家要做的动作 = 把那几次合格攻击打完
                // （次数用完那一刻写完整 CD，CD 转好后才能再次施放）。
                case SkillCastFailure.EmpowerCountPending: return "赋能次数还没用完，用完并进入冷却后才能再次施放" + tail;
                default: return "没能放出来" + tail;
            }
        }

        /// <summary>完整提示行：`<技能名>：<人话原因>`；技能名为空时只输出原因。</summary>
        public static string Compose(string displayName, SkillCastFailure reason, string detail)
        {
            string body = Describe(reason, detail);
            return string.IsNullOrEmpty(displayName) ? body : displayName + "：" + body;
        }

        /// <summary>
        /// 失败原因 → <c>dd_cast</c> 回显的稳定 reason 串。
        /// C 片技能粒度施法门（<see cref="SkillCastFailure.NeedHeldWeapon"/>）与激活门
        /// （<see cref="SoulActivationRules.ReasonNeedHeldWeapon"/>）说的是同一件事 ⇒ 复用同一本地化键，
        /// 保证 dd_cast 在两条门各自拒放时回显同一 <c>reason=skill_need_holdweapon</c>
        /// （断言 t02 W01 cast denied reason holdweapon 依赖）。其余枚举无本地化键，回显枚举名（稳定契约）。
        /// </summary>
        public static string ReasonKey(SkillCastFailure reason)
        {
            switch (reason)
            {
                case SkillCastFailure.NeedHeldWeapon: return SoulActivationRules.ReasonNeedHeldWeapon;
                default: return reason.ToString();
            }
        }

        /// <summary>
        /// 节流判定：同一原因在 <paramref name="throttleSeconds"/> 内只提示一次；原因变化立即提示。
        /// 时间轴由调用方给（Unity 侧传 Time.time，xUnit 传构造时间），本函数无状态、可直测。
        ///
        /// <para><paramref name="bypassThrottle"/> = false（默认）⇒ 走正常节流（全仓既有调用点的行为）。
        /// true ⇒ **恒可提示**（节流不生效）。这是给「这条提示还伴随一个玩家看不见的状态变更」开的**唯一**口子：
        /// 落点类拒绝会把玩家选的落点**清掉**（<c>TraversalRuntime.ClearRejectedMarkedPoint</c>），那句原因一旦被节流吞掉，
        /// 玩家只会看到落点莫名消失、读不到为什么（端内实测的原形：只剩「落点不可用，已清除」）。
        /// **禁把它当「这条话我想多说两遍」的开关**——它是「不可见的状态变更必须每次告知」的口径，不是免节流牌。</para>
        ///
        /// <para>唯一消费点 = <c>TraversalRuntime.RejectMarkedPointCast</c>（源码锁 `MarkedPointReject_BypassThrottle_*`
        /// 扫全 `src/` 断言 `bypassThrottle: true` 恰 1 处）。</para>
        /// </summary>
        public static bool ShouldReport(
            SkillCastFailure reason,
            SkillCastFailure lastReason,
            bool hasLast,
            float lastReportTime,
            float now,
            float throttleSeconds,
            bool bypassThrottle = false)
        {
            if (bypassThrottle) return true;
            if (!hasLast) return true;
            if (reason != lastReason) return true;
            float window = throttleSeconds > 0f ? throttleSeconds : 0f;
            return now - lastReportTime >= window;
        }

        /// <summary>
        /// 是否给提示音：只有「玩家需要改变操作」的失败才响（超距/无魂力/冷却/无目标/未探索），
        /// 遇墙止步、原地、目标不可用这类「已经告诉你结果了」不额外加噪音。
        /// 与文本单源并列：新增原因必须在这里显式表态，避免默认响铃刷屏。
        /// </summary>
        public static bool WantsSound(SkillCastFailure reason)
        {
            switch (reason)
            {
                case SkillCastFailure.OutOfRange:
                case SkillCastFailure.NoSpirit:
                case SkillCastFailure.OnCooldown:
                case SkillCastFailure.NoTarget:
                case SkillCastFailure.Unexplored:
                case SkillCastFailure.NoStamina:
                case SkillCastFailure.NoHp:
                case SkillCastFailure.NoItem:
                case SkillCastFailure.NoCharge:
                // m8-s07-meteor：两种地图选点拒绝都是「改变操作就能成功」——
                // 区块未加载 → 靠近一点；室内 → 走出去。它们与「冷却/超距」同族，必须响铃（片 2.1 / 红队 A5 反转）。
                case SkillCastFailure.TargetAreaNotReady:
                case SkillCastFailure.InteriorBlocked:
                // m8-s07-meteor 片 3：「还没选落点」同样是「改变操作就能成功」——面板/命令旁路走到这里时
                // 响铃提醒玩家「先选点」（正常技能键路径会被武装态拦在前面，根本不会走到文案）。
                case SkillCastFailure.NoMapPoint:
                // C 片：本档同样「改变操作就能成功」（把那件武魂武器拿回手上/按 U 重召），与冷却/超距同族 ⇒ 响。
                // 刻意不跟着 CasterUnavailable 走 false：那档是「状态不对，当场无从下手」，本档有明确动作可做。
                case SkillCastFailure.NeedHeldWeapon:
                // 次数型赋能施放闸门：与冷却同族 —— 打完剩余次数就能成功，属「改变操作就能成功」⇒ 响。
                case SkillCastFailure.EmpowerCountPending:
                    return true;
                // refine#3 P2：三新枚举显式表态（不响）——空槽/被动/数据缺失都是「已经告诉你结果了」
                // 的信息性/错误性拒绝，不是「改变操作就能成功」的失败，不额外加噪音。
                // M8-14：预算/限速/同意拒绝/写门拒收同为信息性拒绝，不响。
                // v3.2 第 3 步：额度不足也是信息性拒绝（当场改不了，需长期成长），不响。
                case SkillCastFailure.NoSkillInSlot:
                case SkillCastFailure.PassiveSkill:
                case SkillCastFailure.DataMissing:
                case SkillCastFailure.OverBudget:
                case SkillCastFailure.RateLimited:
                case SkillCastFailure.ConsentDeclined:
                case SkillCastFailure.RegistryRejected:
                case SkillCastFailure.SoulBudget:
                case SkillCastFailure.RegistryMissing:
                    return false;
                default:
                    return false;
            }
        }
    }
}
