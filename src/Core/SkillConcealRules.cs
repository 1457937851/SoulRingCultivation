using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // P2 波 · 片 2 · P2-1「隐形 / 烟幕遮蔽」——纯规则层（零 Unity、零宿主依赖）。
    //
    // 本文件是四件事的唯一真源（p2-wave-spec §1.3）：
    //   ① 两个旗标名（数据侧 `set_cooldown_or_flag` 的 flag 值）；
    //   ② 四个 ZDO 键的字面量（`dd_conceal_until` / `dd_conceal_x` / `dd_conceal_z` / `dd_conceal_radius`）
    //      —— 宿主任意文件**一律引用常量**，禁再写一遍字面量（源码锁 ④）；
    //   ③ 租约与发布节拍（1.5s / 0.5s）；
    //   ④ 「我这一拍该往自己 ZDO 上写什么」的判定（<see cref="ResolveSelf"/>）与
    //      「观察端我这个位置看不看得见」的判定（<see cref="BlocksSight"/>）。
    //
    // 键语义（**单一含义，无键级歧义**，spec §1.3-②）：四个键只描述「遮住我的那个圆」——
    //   · radius &lt;= 0 ⇒ 「我是绝对隐形（无圆）」（潜影疾行）；
    //   · radius &gt;  0 ⇒ 「我被圆心 (x,z)、半径 radius 的幕遮着」（烟雾）。
    //   不区分「幕主」与「幕内人」两种身份（这正是 R1 缺域心的根因）：幕内人抄到圆后
    //   以同样四键**再发布**，就是采用链（T9/T10 的来源）。
    //
    // 时间基准：<c>UntilAt</c> 一律是**网络时钟**（宿主传 <c>SoulRing.NetNow()</c> = ZNet.GetTimeSeconds）；
    //   纯规则只吃调用方给的 now，自己不看任何时钟（xUnit 可逐位复现）。
    // ============================================================================================

    /// <summary>
    /// 一个「遮住我的圆」的纯数据镜像（宿主用域登记 / 队友 ZDO 两种来源各自填进来）。
    /// <para>
    /// <see cref="UntilAt"/> 的口径随来源不同、但**含义相同**——「这个圆在哪个时刻之后不再可信」：
    /// 自己造的烟幕 = 域的到期时刻；队友发布的圆 = 那个租约的到期时刻。两者都由宿主换算到网络时钟域。
    /// </para>
    /// </summary>
    public readonly struct ConcealCircle
    {
        public readonly float X;
        public readonly float Z;
        public readonly float Radius;
        public readonly float UntilAt;

        public ConcealCircle(float x, float z, float radius, float untilAt)
        {
            X = x;
            Z = z;
            Radius = radius;
            UntilAt = untilAt;
        }
    }

    /// <summary>
    /// 本拍要发布到**自己**玩家 ZDO 上的遮蔽态（四键的唯一来源）。
    /// <see cref="Concealed"/> = false ⇒ 宿主写 <c>until=0</c>（不留残影，spec §1.3-③ 第 3 条）。
    /// </summary>
    public readonly struct ConcealSelfState
    {
        public readonly bool Concealed;
        public readonly float Cx;
        public readonly float Cz;
        public readonly float Radius;
        public readonly float UntilAt;

        public ConcealSelfState(bool concealed, float cx, float cz, float radius, float untilAt)
        {
            Concealed = concealed;
            Cx = cx;
            Cz = cz;
            Radius = radius;
            UntilAt = untilAt;
        }

        /// <summary>是否为「绝对隐形」态（无圆）。</summary>
        public bool IsAbsolute { get { return Concealed && SkillConcealRules.IsAbsolute(Radius); } }
    }

    /// <summary>P2-1 隐形 / 烟幕遮蔽的纯规则单源（判定与常量都在这里，宿主只负责读写 ZDO 与打补丁）。</summary>
    public static class SkillConcealRules
    {
        // ---------------- 旗标名（数据面 `set_cooldown_or_flag` 的 flag 值） ----------------

        /// <summary>潜影疾行（W06_A08a）：进入绝对隐形；出伤即解除。</summary>
        public const string FlagStealth = "dd_stealth";

        /// <summary>烟雾（W06_A06a）：本域是一个「遮蔽圆」；域内的人被幕遮着（幕内互见）。</summary>
        public const string FlagSmokeConceal = "dd_smoke_conceal";

        // ---------------- 时间常量（宿主禁写第二份字面量） ----------------

        /// <summary>
        /// ZDO 租约长度（网络时钟秒）。写端每 <see cref="PublishIntervalSeconds"/> 刷新一次 ⇒
        /// 退世界/崩溃/被踢最多残留一个租约（T7：脏值 1.5s 内自失效）。
        /// </summary>
        public const float LeaseSeconds = 1.5f;

        /// <summary>发布节拍（本地 Time.time 秒）：0.5s 一拍，等于租约的 1/3（丢两拍才失效）。</summary>
        public const float PublishIntervalSeconds = 0.5f;

        /// <summary>烟幕域的默认存续（= 数据侧 duration 10s 的同一口径；域没报 expireAt 时的兜底）。</summary>
        public const float DefaultDurationSeconds = 10f;

        // ---------------- 四个 ZDO 键（字面量只许出现在本文件） ----------------

        /// <summary>租约到期（网络时钟秒；&lt;= now ⇒ 本 ZDO 上的遮蔽全部不可信）。</summary>
        public const string KeyUntil = "dd_conceal_until";

        /// <summary>幕心 x（世界坐标；绝对隐形态写 0）。</summary>
        public const string KeyCx = "dd_conceal_x";

        /// <summary>幕心 z（世界坐标；绝对隐形态写 0）。</summary>
        public const string KeyCz = "dd_conceal_z";

        /// <summary>遮蔽圆半径（0 = 绝对隐形；&gt;0 = 被该半径的幕遮着）。</summary>
        public const string KeyRadius = "dd_conceal_radius";

        // ---------------- 判据 ----------------

        /// <summary>半径 &lt;= 0 ⇒ 绝对隐形（无圆）；&gt; 0 ⇒ 被某个圆遮着。</summary>
        public static bool IsAbsolute(float radius)
        {
            return radius <= 0f;
        }

        /// <summary>租约是否仍可信（右开区间：<c>now == UntilAt</c> 即失效，与「到点即灭」同口径）。</summary>
        public static bool IsLeaseActive(float untilAt, float now)
        {
            return now < untilAt;
        }

        /// <summary>
        /// 观察者是否落在圆内（**圆周算内**：防边界抖动，与 T4「幕内互见」同向）。
        /// 绝对隐形（radius &lt;= 0）没有面积概念 ⇒ 恒 false（由 <see cref="IsAbsolute"/> 单独判）。
        /// </summary>
        public static bool Contains(float x, float z, float cx, float cz, float radius)
        {
            if (IsAbsolute(radius)) return false;
            float dx = x - cx;
            float dz = z - cz;
            return dx * dx + dz * dz <= radius * radius;
        }

        /// <summary>
        /// 观察端判据：观察者**在圆外** ⇒ 看不见（返回 true = 遮住）。
        /// <para>
        /// 为何只回答「圆外」：目标一侧已自证「我在幕内」（它自己发布的圆必然包含它自己），
        /// 所以这里只需要拿观察者的水平位置跟同一个圆比一次 —— 这就是 T4（幕内互见）与 T5（幕外不可见）
        /// 的全部差别，也是「不做绝对隐身」的落点。
        /// </para>
        /// <para>绝对隐形（radius &lt;= 0）不走这里（那是 <c>GetStealthFactor</c> 的活）：返回 false。</para>
        /// </summary>
        public static bool BlocksSight(float observerX, float observerZ, float cx, float cz, float radius)
        {
            if (IsAbsolute(radius)) return false;
            return !Contains(observerX, observerZ, cx, cz, radius);
        }

        /// <summary>
        /// 发布端判定（唯一实现）：给我这一拍该写出去的四键。
        /// <para>优先级（spec §1.3-③）：**绝对隐形 &gt; 自己造的烟幕 &gt; 队友发布的圆 &gt; 什么都无**。</para>
        /// <para>
        /// 为什么自己造的域优先于队友的圆：同一个人同时隐形又在自家幕里时，隐形是更强语义（任何距离不可见），
        /// 而幕只是「幕外看不见」；反过来（先取幕）会让隐形退化成幕遮，肉眼可辨。
        /// </para>
        /// <para>
        /// 采用链（T10）：<paramref name="peerCircles"/> 里的条目本身就是「别人抄到再发布」的圆 ⇒
        /// 幕主离开后，只要还有人在幕内，圆就继续被下一层人接手发布，直到幕内无人自然消失。
        /// </para>
        /// </summary>
        /// <param name="stealth">本地是否持隐形旗标（<see cref="FlagStealth"/>）。</param>
        /// <param name="x">本地水平 x。</param>
        /// <param name="z">本地水平 z。</param>
        /// <param name="now">网络时钟秒（仅供租约与本次发布的到期时刻）。</param>
        /// <param name="lease">本次发布的租约长度（秒）。</param>
        /// <param name="ownZones">自己造的烟幕（域登记表）。</param>
        /// <param name="peerCircles">其他玩家 ZDO 上仍在租约内且 radius&gt;0 的圆。</param>
        public static ConcealSelfState ResolveSelf(
            bool stealth,
            float x,
            float z,
            float now,
            float lease,
            IReadOnlyList<ConcealCircle> ownZones,
            IReadOnlyList<ConcealCircle> peerCircles)
        {
            float until = now + Math.Max(0f, lease);

            if (stealth) return new ConcealSelfState(true, 0f, 0f, 0f, until);

            ConcealCircle hit;
            if (TryFindContaining(ownZones, x, z, now, out hit)) return new ConcealSelfState(true, hit.X, hit.Z, hit.Radius, until);
            if (TryFindContaining(peerCircles, x, z, now, out hit)) return new ConcealSelfState(true, hit.X, hit.Z, hit.Radius, until);

            // 都没有 ⇒ 立刻清（until=0），绝不把上一拍的圆留在 ZDO 上（T5：离开幕/幕到期即恢复）
            return new ConcealSelfState(false, 0f, 0f, 0f, 0f);
        }

        private static bool TryFindContaining(IReadOnlyList<ConcealCircle> circles, float x, float z, float now, out ConcealCircle hit)
        {
            hit = default(ConcealCircle);
            if (circles == null) return false;
            for (int i = 0; i < circles.Count; i++)
            {
                ConcealCircle c = circles[i];
                if (!IsLeaseActive(c.UntilAt, now)) continue;   // 到期/脏值的圆一律不可信（T7）
                if (IsAbsolute(c.Radius)) continue;             // 绝对隐形不构成可采用的圆
                if (!Contains(x, z, c.X, c.Z, c.Radius)) continue;
                hit = c;
                return true;
            }
            return false;
        }

        // ---------------- 烟幕域禁跟随判据（区域跟随恢复批 zone-follow，2026-12-20 尘拍板） ----------------

        /// <summary>旗标名是否烟幕遮蔽（去空白后逐字比较；与运行期 DdPersistentZone.HasSmokeConcealPayload 同值口径）。</summary>
        public static bool IsSmokeConcealFlag(string raw)
        {
            return string.Equals((raw ?? "").Trim(), FlagSmokeConceal, StringComparison.Ordinal);
        }

        /// <summary>效果块列表里是否带烟幕遮蔽旗标载荷（set_cooldown_or_flag 且 flag = dd_smoke_conceal）。</summary>
        public static bool HasSmokeConcealPayload(IList<SkillDefPayloadV3> payloads)
        {
            if (payloads == null) return false;
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.SetCooldownOrFlag) continue;
                if (p.Params == null) continue;
                string raw;
                if (!p.Params.TryGetValue("flag", out raw)) continue;
                if (IsSmokeConcealFlag(raw)) return true;
            }
            return false;
        }

        /// <summary>
        /// 烟幕遮蔽域禁跟随（lint 红码 `smoke_zone_follow_forbidden` 的判据单源；工坊写侧与运行期兜底共用）：
        /// 投送 = persistent_zone ∧ follow_caster 开 ∧ 载荷带烟幕旗标。
        /// 隐蔽判定用登记时的固定圆心（DdPersistentZone.SetSmokeRegistered），域跟人走会让幕心与域心错位。
        /// </summary>
        public static bool IsSmokeZoneFollowForbidden(SkillDelivery delivery, IDictionary<string, string> deliveryParams,
            IList<SkillDefPayloadV3> payloads)
        {
            return delivery == SkillDelivery.PersistentZone
                   && ZoneFollowRules.IsFollowOn(deliveryParams)
                   && HasSmokeConcealPayload(payloads);
        }
    }
}
