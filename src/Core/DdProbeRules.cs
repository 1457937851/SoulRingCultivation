using System;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // J 片「调试桥 · 伤害对照」的**纯规则**（零 Unity / 零 BepInEx / 零状态 / 零 IO）。
    //
    // 为什么需要：端内 goto / tp 被本地服务器（同进程 server:true）的位置权威挡掉——回显说成功，
    // dd_pos 的坐标却一动不动 ⇒「附体增伤只在空手生效」这类判据**做不成同距离对照**
    // （自己走位走不准，靶怪也不可能每次摆在同一距离）。改成由模组自己调 Player.TeleportTo
    // （本地玩家是权威，走得到）后，还差两件可复算的东西：位移距离怎么夹、回显文本长什么样。
    //
    // 职责边界（与 ProbeFormatRules 同范式）：本类只回答纯问题——
    //   ① 玩家位移距离该夹到多少（<see cref="ClampApproach"/> / <see cref="TryParseApproachMeters"/>）；
    //   ② 位移与靶距那几行文本该长什么样（<see cref="ApproachFromLine"/> / <see cref="ApproachTargetLine"/> /
    //      <see cref="DummyDistanceLine"/> / <see cref="ApproachClampNotice"/>）；
    //   ③ K 片 dd_hidehands（模拟原版隐藏手持槽）的模式词解析与四槽回显（<see cref="ParseHideHands"/> /
    //      <see cref="HideHandsResultLine"/> / <see cref="HideHandsBadLine"/>）。
    // 真正的取值（transform / Physics.Raycast / ZoneSystem / Player.TeleportTo）全在宿主
    // src/ConsoleCommands.cs —— Unity 侧 xUnit 构造不出来，下沉到 Core 才拿得到行为锁
    // （红线 7：存在性锁 != 行为锁）。
    //
    // 红线：零新 cfg / schema / ZDO / RPC / CSV 键；零产品行为改动；纯调试桥，只在 dd_* 命令里被调到。
    // ============================================================================================

    /// <summary>dd_hidehands（K 片）的动作词：Bad = 参数看不懂（只回用法，绝不动手持槽）。</summary>
    public enum DdHideHandsMode
    {
        Bad,
        On,
        OnRight,
        Off,
        Status
    }

    /// <summary>dd_approach / dd_dummydist / dd_hidehands 的纯规则（距离夹取 + 回显文本）。</summary>
    public static class DdProbeRules
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>dd_approach 无参数时的默认位移距离（米）。1.5 = 略超原版攻击判定距离，贴身对照够用。</summary>
        public const float ApproachDefaultMeters = 1.5f;

        /// <summary>位移距离下界（米）。0 = 原地吸附一次地面（「上/下坡对齐」这类对照用）。</summary>
        public const float ApproachMinMeters = 0f;

        /// <summary>
        /// 位移距离上界（米）。20 是刻意的小上限：本命令服务于「靶距对照」，不是传送器
        /// （远距离位移有原版 goto/传送门与既有位移技能链，别在这里开第二个口子）。
        /// </summary>
        public const float ApproachMaxMeters = 20f;

        // ---------------- 距离解析与夹取 ----------------

        /// <summary>
        /// 参数解析（InvariantCulture + <see cref="NumberStyles.Float"/>：`.` 恒为小数点，
        /// 端内 zh-CN 区域不会把 "1.5" 读成 15）。空 / 非数字 / 非有限值（NaN、±Infinity）一律返回 false
        /// （=「这不是数字」，由命令回一句人话；绝不猜一个距离就动玩家）。成功时 <paramref name="meters"/>
        /// 是**未夹取**的原始值，越界交给 <see cref="ClampApproach"/>。
        /// </summary>
        public static bool TryParseApproachMeters(string raw, out float meters)
        {
            meters = ApproachDefaultMeters;
            if (string.IsNullOrEmpty(raw)) return false;
            float parsed;
            if (!float.TryParse(raw.Trim(), NumberStyles.Float, Inv, out parsed)) return false;
            if (float.IsNaN(parsed) || float.IsInfinity(parsed)) return false;
            meters = parsed;
            return true;
        }

        /// <summary>
        /// 把请求距离夹进 [<see cref="ApproachMinMeters"/>, <see cref="ApproachMaxMeters"/>]。
        /// NaN 回落到 <see cref="ApproachDefaultMeters"/>（「没有距离」按默认走：NaN 一旦进 Vector3，
        /// 玩家坐标会整体变 NaN 并写回 ZDO，是最难收拾的一类事故）。±Infinity 由两个比较自然夹到两端。
        /// </summary>
        public static float ClampApproach(float meters)
        {
            if (float.IsNaN(meters)) return ApproachDefaultMeters;
            if (meters < ApproachMinMeters) return ApproachMinMeters;
            if (meters > ApproachMaxMeters) return ApproachMaxMeters;
            return meters;
        }

        /// <summary>
        /// 越界提示（人话）：未越界 ⇒ null（**不必提示**，调用方直接跳过）。
        /// 已越界 ⇒ 明确写出「请求值 → 实际值 + 允许区间」，避免「我给了 50 却只走了 20」这种无声偏差。
        /// 阈值 0.0005 = 两位小数四舍五入后的显示精度，夹取只差浮点尾数时不刷无意义的提示。
        /// </summary>
        public static string ApproachClampNotice(float requested, float clamped)
        {
            if (float.IsNaN(requested) || Math.Abs(requested - clamped) < 0.0005f) return null;
            return "dd: approach meters=" + ProbeFormatRules.TwoDecimals(requested)
                + " 越界，已夹到 " + ProbeFormatRules.TwoDecimals(clamped)
                + "（允许 " + ApproachMinMeters.ToString("0", Inv) + ".." + ApproachMaxMeters.ToString("0", Inv) + "）";
        }

        // ---------------- dd_approach：移动前后各一行 ----------------

        /// <summary>`dd: approach from x,y,z`（移动前坐标，与 dd_pos 同两位小数口径）。</summary>
        public static string ApproachFromLine(float x, float y, float z)
        {
            return "dd: approach from " + PositionToken(x, y, z);
        }

        /// <summary>
        /// `dd: approach target x,y,z dist=… ok=… pending=…`（目标点 + 是否被原版受理 + 是否仍在途）。
        /// `ok=0`（在途 / 2s 传送冷却被原版拒 ⇒ 要重试）与 `pending=1`（已受理但落地在 UpdateTeleport 的
        /// 后续帧，这一帧 transform 还没动 ⇒ 等一帧再 `dd_pos` 确认）必须分开看，别混成一个「没动」。
        /// </summary>
        public static string ApproachTargetLine(float x, float y, float z, float meters, bool started, bool pending)
        {
            return "dd: approach target " + PositionToken(x, y, z)
                + " dist=" + ProbeFormatRules.TwoDecimals(meters)
                + " ok=" + ProbeFormatRules.BoolToken(started)
                + " pending=" + ProbeFormatRules.BoolToken(pending);
        }

        // ---------------- dd_tp：回归起点固定坐标传送（起点稳健化 B 方案） ----------------

        /// <summary>
        /// dd_tp 的三坐标解析：三个都必须是合法有限浮点（InvariantCulture + <see cref="NumberStyles.Float"/>，
        /// `.` 恒为小数点）。任一个空 / 非数字 / NaN / ±Infinity ⇒ false（回用法，**绝不猜坐标就动玩家**）。
        /// <para>为什么坐标不做夹取：本命令服务于「回归起点固定坐标」——坐标来自实核过的干地，越界即错误，
        /// 应让调用方（命令/脚本）看到失败而不是被静默夹到别处。</para>
        /// </summary>
        public static bool TryParseTpCoords(string xRaw, string yRaw, string zRaw, out float x, out float y, out float z)
        {
            x = 0f; y = 0f; z = 0f;
            if (string.IsNullOrEmpty(xRaw) || string.IsNullOrEmpty(yRaw) || string.IsNullOrEmpty(zRaw)) return false;
            if (!float.TryParse(xRaw.Trim(), NumberStyles.Float, Inv, out x)) return false;
            if (!float.TryParse(yRaw.Trim(), NumberStyles.Float, Inv, out y)) return false;
            if (!float.TryParse(zRaw.Trim(), NumberStyles.Float, Inv, out z)) return false;
            if (float.IsNaN(x) || float.IsInfinity(x)) return false;
            if (float.IsNaN(y) || float.IsInfinity(y)) return false;
            if (float.IsNaN(z) || float.IsInfinity(z)) return false;
            return true;
        }

        /// <summary>`dd: tp from x,y,z`（移动前坐标，与 dd_pos 同两位小数口径）。</summary>
        public static string TpFromLine(float x, float y, float z)
        {
            return "dd: tp from " + PositionToken(x, y, z);
        }

        /// <summary>`dd: tp target x,y,z ok=… pending=…`（目标点 + 是否被原版受理 + 是否仍在途）。</summary>
        public static string TpTargetLine(float x, float y, float z, bool started, bool pending)
        {
            return "dd: tp target " + PositionToken(x, y, z)
                + " ok=" + ProbeFormatRules.BoolToken(started)
                + " pending=" + ProbeFormatRules.BoolToken(pending);
        }

        // ---------------- dd_dummydist：靶距（水平 / 高度差） ----------------

        /// <summary>
        /// `dd: dummy dist=… hdist=… hp=…/…`；无靶 ⇒ `dd: dummy=none`（与 dd_dummyhp 同 token，端内一眼可辨）。
        /// dist = 水平距离（只取 XZ，**不受双方站在坡上/台上影响**，这才是「同距离对照」的正确口径）；
        /// hdist = 高度差**绝对值**（|Δy|：只看落差多少；方向由坐标本身表达，避免两组数各读一半）；
        /// hp 沿用 dd_dummyhp 的 `0.0/0.0` 口径（两行可直接对读）。
        /// </summary>
        public static string DummyDistanceLine(bool hasDummy, float horizontalDistance, float heightDifference,
            float health, float maxHealth)
        {
            if (!hasDummy) return "dd: dummy=none";
            return "dd: dummy dist=" + ProbeFormatRules.TwoDecimals(horizontalDistance)
                + " hdist=" + ProbeFormatRules.TwoDecimals(heightDifference)
                + " hp=" + health.ToString("0.0", Inv) + "/" + maxHealth.ToString("0.0", Inv);
        }

        /// <summary>`x,y,z` 两位小数（与 dd_pos 的 `0.00` 口径一致，端内可逐字比对）。</summary>
        private static string PositionToken(float x, float y, float z)
        {
            return ProbeFormatRules.TwoDecimals(x) + "," + ProbeFormatRules.TwoDecimals(y) + "," + ProbeFormatRules.TwoDecimals(z);
        }

        // ---------------- dd_hidehands（K 片）：模式解析 + 四槽回显 ----------------

        /// <summary>空槽回显标记 `&lt;none&gt;`（与 ProbeFormatRules.NoneToken 的 `none` 分开：
        /// 四槽要与真物品名同格对照，尖括号是「这一格空着」的显式标记，与「没查到」区分）。</summary>
        public const string HideHandsEmptySlot = "<none>";

        /// <summary>
        /// dd_hidehands 的模式词解析。大小写不敏感、前后空白容忍（端内敲 `ON` / ` off ` 不该报错）；
        /// 空串（含纯空白）⇒ <see cref="DdHideHandsMode.Status"/>（敲命令不带参数 = 只想看四槽现状）；
        /// `onright` 与 `on-right` 同义（前者是规范形，后者只是手滑容忍）；其余任何值 ⇒
        /// <see cref="DdHideHandsMode.Bad"/>（命令回一句用法，**绝不猜一个动作去动玩家的手持槽**）。
        /// </summary>
        public static DdHideHandsMode ParseHideHands(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return DdHideHandsMode.Status;
            switch (raw.Trim().ToLowerInvariant())
            {
                case "": return DdHideHandsMode.Status;
                case "on": return DdHideHandsMode.On;
                case "onright": return DdHideHandsMode.OnRight;
                case "on-right": return DdHideHandsMode.OnRight;
                case "off": return DdHideHandsMode.Off;
                case "status": return DdHideHandsMode.Status;
                default: return DdHideHandsMode.Bad;
            }
        }

        /// <summary>
        /// 模式 → 回显 token。`OnRight` 统一印规范形 `onright`（端内 grep / 回归脚本只认一种写法；
        /// `on-right` 只是输入别名，不回显）。`Bad` 在命令里已提前 return，这里仍兜底印 `bad`。
        /// </summary>
        public static string HideHandsModeToken(DdHideHandsMode mode)
        {
            switch (mode)
            {
                case DdHideHandsMode.On: return "on";
                case DdHideHandsMode.OnRight: return "onright";
                case DdHideHandsMode.Off: return "off";
                case DdHideHandsMode.Status: return "status";
                default: return "bad";
            }
        }

        /// <summary>
        /// `dd: hidehands on result=True hiddenRight=武魂·青铜剑 hiddenLeft=&lt;none&gt; handRight=&lt;none&gt; handLeft=&lt;none&gt;`
        /// 四槽分两组：`hidden*` = 原版搬进 m_hidden*Item 的隐藏槽（「隐藏槽不瞬灰、不误拒施法」的判据槽）；
        /// `hand*` = 当前手持槽（搬走之后才该是空的）。`status` 模式同样印四槽（只读也要能看清现在藏在哪）。
        /// `result` 印 `True`/`False`（C# 原样；与 `ok=`/`pending=` 的 1/0 是**不同字段族**，别混读）：
        /// `on`/`onright` 的原版返回值语义是「是否真有手持物被搬走」（空手 ⇒ False，不是命令失败）。
        /// </summary>
        public static string HideHandsResultLine(DdHideHandsMode mode, bool result,
            string hiddenRight, string hiddenLeft, string handRight, string handLeft)
        {
            return "dd: hidehands " + HideHandsModeToken(mode)
                + " result=" + (result ? "True" : "False")
                + " hiddenRight=" + SlotToken(hiddenRight)
                + " hiddenLeft=" + SlotToken(hiddenLeft)
                + " handRight=" + SlotToken(handRight)
                + " handLeft=" + SlotToken(handLeft);
        }

        /// <summary>`dd: hidehands bad arg=sleep（用法 on|onright|off|status）`——乱入值只回一句用法。</summary>
        public static string HideHandsBadLine(string raw)
        {
            return "dd: hidehands bad arg=" + SlotToken(raw) + "（用法 on|onright|off|status）";
        }

        /// <summary>
        /// `off` 的失败提示：反射取不到 `Humanoid.ShowHandItems`（原版改名 / 改签名）时把原因写清——
        /// 否则回显里只剩 `result=False`，端内会误判成「隐藏槽怎么都收不回来」。
        /// </summary>
        public static string HideHandsShowMissingLine()
        {
            return "dd: hidehands off unavailable（反射取不到 Humanoid.ShowHandItems，原版可能改名或改签名）";
        }

        /// <summary>槽名 → 回显 token；null / 空串 ⇒ <see cref="HideHandsEmptySlot"/>。</summary>
        private static string SlotToken(string slot)
        {
            return string.IsNullOrEmpty(slot) ? HideHandsEmptySlot : slot;
        }
    }
}
