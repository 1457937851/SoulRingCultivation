using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 伤害重定向的**方向**（两个变体共用一族运行时，只有这一维不同）。
    ///
    /// <para><see cref="ToEnemies"/> = 荆棘领域：把你承受的伤害按 <c>ratio</c> 复制给半径内的敌对怪；
    /// <see cref="ToBuildings"/> = 工坊领域：把伤害转嫁给半径内的己方建筑（自身只留 <c>self_take_pct</c>）。
    /// 两者共用 <see cref="DamageRedirectRuntime"/> 的单槽 profile 与 <see cref="DamageRedirectRules.ResolveSplit"/>
    /// 的唯一一套算术——**禁按方向各写一份分流公式**（C 波规格 §3.3-1「单源」裁决）。</para>
    /// </summary>
    public enum RedirectAim
    {
        /// <summary>分给怪（荆棘领域；`redirect_mode=to_enemies`）。</summary>
        ToEnemies,
        /// <summary>转给建筑（工坊领域；`redirect_mode=to_buildings`）。</summary>
        ToBuildings
    }

    /// <summary>
    /// 一次重定向的**结算形状**（<see cref="DamageRedirectRules.ResolveSplit"/> 的返回）。
    ///
    /// <para><b>均分口径</b>（片 4c-1 推翻 R3 的 A3「吃满」裁决）：<see cref="PerTargetFull"/> 是**均分后每一只**目标吃到的量
    /// （= 总量 × 生效 ratio ÷ 目标数），因此 <see cref="Redirected"/> 就是本发转移总量
    /// （= total × ratio，与目标数无关），**绝不回写自身、绝不用于反算 <see cref="SelfDamage"/>**——
    /// 自身恒按 <c>total × (1 − ratio)</c> 算（照 G1：怪少不返还）；用 <c>total − perTarget</c> 反推会把自留从 40 变 85。</para>
    /// </summary>
    public struct DamageRedirectSplit
    {
        /// <summary>不重定向（本次沿用旧行为：自己全吃）。**全部字段为 0**，调用方必须读该值自带的语义时不缩放。</summary>
        public static readonly DamageRedirectSplit None = new DamageRedirectSplit();

        /// <summary>自身最终承受的伤害（已钳制，≥0）。调用方用它 / 原始总量得到缩放系数。</summary>
        public float SelfDamage;

        /// <summary>**均分后每一只**目标承受的转移伤害（= 总量 × 生效 ratio ÷ 目标数；无目标时为 0）。</summary>
        public float PerTargetFull;

        /// <summary>真正会挨到的目标数（= min(请求 count, 实际可用数)，且 ≤ <see cref="DamageRedirectRules.MaxCount"/>）。</summary>
        public int EffectiveCount;

        /// <summary>本发一共转出去的伤害总量（= 总量 × 生效 ratio = <see cref="PerTargetFull"/> × <see cref="EffectiveCount"/>）。</summary>
        public float Redirected;

        /// <summary>本次是否真的转移了伤害（统计量 &gt; 0）；仅供日志/观感判断，**不参与自身减伤判定**。</summary>
        public bool HasRedirected { get { return Redirected > 0.0001f; } }
    }

    /// <summary>
    /// C 波 · S4 · C3（伤害重定向）**纯规则单源**：键名/边界/方向词表/均分口径的分配算术。
    ///
    /// <para><b>为什么算术必须在 Core</b>：这是本片唯一会**同时改「自己吃什么」和「别人吃什么」**的算式，
    /// 且是本波玩法后果最大的一片（规格 §10 S4「主模型档起」）。放 Core 才能被 xUnit 用真值表直测；
    /// 放进宿主就只能靠端内目检，而「均分 vs 每只吃全额」恰恰是端内最难看出差别的两类错
    /// （被 1 只怪围时两者都是 60，只有在 2 只以上才分叉——所以规格把「去掉 /count」列为**必抓变异**）。</para>
    ///
    /// <para><b>五键</b>（R3 已撤 <c>per_target_cap</c>）：<c>redirect_mode</c>（必填，两值闭集）/
    /// <c>ratio</c> / <c>radius</c> / <c>count</c> / <c>self_take_pct</c>。
    /// 前四个是泛用键（ratio/radius/count 与其它效果块同名同义），只有 <c>redirect_mode</c> 与
    /// <c>self_take_pct</c> 是本 kind 新名——两者都必须同时进
    /// <c>SkillParamRules.PayloadParamKeys</c> 全局白名单与 per-kind 放行表（少登一处 = 能存能读但拿不到参数）。</para>
    ///
    /// <para><b>钳制口径（与语法层分工）</b>：语法层（<c>SkillParamRules.CheckPayloadExtensions</c>）只拒
    /// 「不是数字 / 不是两值之一」；<b>区间钳制</b>在本类做（<see cref="ClampRatio"/> /
    /// <see cref="ClampCount"/> / <see cref="ClampSelfTakePct"/>），运行时与编辑器同一对常量。
    /// 为什么不硬拒 ratio&gt;0.9：那是**平衡决定**不是语法错（写 1.0 想「完全免伤」的意图合理，
    /// 只是数值上限归本波；lint 黄 <c>redirect_ratio_extreme</c> 当面说清「会被钳」）。</para>
    /// </summary>
    public static class DamageRedirectRules
    {
        // ---------------- 键名（与 SkillV2Enums.PayloadParamKeys 同批登记） ----------------

        /// <summary>`redirect_mode`：分给怪还是转给建筑（必填，两值闭集；无模式 = 不知道分给谁）。</summary>
        public const string RedirectModeKey = "redirect_mode";

        /// <summary>`ratio`：转移比例（0~1 写出，运行时钳到 [0, <see cref="MaxRatio"/>]）。</summary>
        public const string RatioKey = "ratio";

        /// <summary>`radius`：搜索半径（米；未写 = <see cref="DefaultRadiusMeters"/>）。</summary>
        public const string RadiusKey = "radius";

        /// <summary>`count`：最多打到几个目标（整数；未写 = <see cref="DefaultCount"/>，运行时钳到 [1, <see cref="MaxCount"/>]）。</summary>
        public const string CountKey = "count";

        /// <summary>**本 kind 新键**：`self_take_pct` 自身仍承受的比例（只有建筑变体消费；0 = 全额转嫁）。</summary>
        public const string SelfTakePctKey = "self_take_pct";

        // ---------------- 方向词表（wire 单源） ----------------

        public const string ToEnemiesWire = "to_enemies";
        public const string ToBuildingsWire = "to_buildings";

        /// <summary>`redirect_mode` 的合法写法（编辑器下拉 / 拒红文案 / 外放 schema 同源）。</summary>
        public static readonly IReadOnlyList<string> AimWireNames = new[] { ToEnemiesWire, ToBuildingsWire };

        /// <summary>`redirect_mode` 合法值列表（错误文案用；口径 = <see cref="AimWireNames"/>）。</summary>
        public static string AimWireList { get { return string.Join(" / ", AimWireNames); } }

        // ---------------- 边界与缺省 ----------------

        /// <summary>
        /// <c>ratio</c> 上钳（0.9）。规格 §3.5：留 10% 自身伤害是「重定向」而不是「无伤」的下限；
        /// 写 1.0 的意图可以理解（完全免伤），但那是平衡决定的越界，运行时钳到本值并记日志。
        /// </summary>
        public const float MaxRatio = 0.9f;

        /// <summary><c>ratio</c> 下钳（0 = 不转移，等于关掉本次重定向）。</summary>
        public const float MinRatio = 0f;

        /// <summary><c>count</c> 下钳（1 = 至少打一只；0 只「不打」没有设计意义——那是不写本块）。</summary>
        public const int MinCount = 1;

        /// <summary>
        /// <c>count</c> 上钳（8）。均分口径下**反伤总量与 count 无关**（恒 total × ratio），count 只决定
        /// 「同时挨打的目标数」——上钳仍保留，防单帧结算面/特效/日志量随目标数爆开，不是平衡旋钮。
        /// </summary>
        public const int MaxCount = 8;

        /// <summary>
        /// <c>count</c> 缺省（2）。规格 §3.3-6 / A2：转建筑是均分 ⇒ 每次受击把转移总量摊到 <c>count</c> 面墙，
        /// 防拆家的旋钮只有「cfg 总开关 + 本缺省取小」，所以这里刻意不用 3~4 这类「看起来更顺手」的值。
        /// </summary>
        public const int DefaultCount = 2;

        /// <summary><c>ratio</c> 缺省（0.5）：一半转出去、一半自己吃，是「有效果但不会瞬间融化」的中点。</summary>
        public const float DefaultRatio = 0.5f;

        /// <summary><c>radius</c> 缺省（8 米）：规格 G1 的示例半径，约等于近战交战的合围半径。</summary>
        public const float DefaultRadiusMeters = 8f;

        /// <summary><c>self_take_pct</c> 下钳（0 = 自己一点不吃，全给建筑）。</summary>
        public const float MinSelfTakePct = 0f;

        /// <summary><c>self_take_pct</c> 上钳（1 = 自己全吃，等于没转嫁——但那样写就是明确的「先摆着」意图，合法）。</summary>
        public const float MaxSelfTakePct = 1f;

        // ---------------- 钳制 ----------------

        /// <summary>
        /// 生效转移比例：脏值（NaN/±Inf）⇒ 0（**不转移**，安全侧）；越界 ⇒ 钳到
        /// [<see cref="MinRatio"/>, <see cref="MaxRatio"/>]。
        /// <para>NaN 为什么落到 0 而不是上钳：上钳会让一个坏值变成「0.9 白免伤」，
        /// 而 0 是「本条定义等于没写」，符合「脏值不静默变成设计值」的既有口径。</para>
        /// </summary>
        public static float ClampRatio(float raw)
        {
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return MinRatio;
            if (raw < MinRatio) return MinRatio;
            if (raw > MaxRatio) return MaxRatio;
            return raw;
        }

        /// <summary>生效目标上限：越界/脏值 ⇒ 钳到 [<see cref="MinCount"/>, <see cref="MaxCount"/>]。</summary>
        public static int ClampCount(int raw)
        {
            if (raw < MinCount) return MinCount;
            if (raw > MaxCount) return MaxCount;
            return raw;
        }

        /// <summary>生效自留比例：脏值（NaN/±Inf）⇒ 0（转嫁优先，安全侧）；越界 ⇒ 钳到 [0, 1]。</summary>
        public static float ClampSelfTakePct(float raw)
        {
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return MinSelfTakePct;
            if (raw < MinSelfTakePct) return MinSelfTakePct;
            if (raw > MaxSelfTakePct) return MaxSelfTakePct;
            return raw;
        }

        /// <summary>
        /// 真正会挨到的目标数 = min(钳制后的 <paramref name="requestedCount"/>, <paramref name="availableCount"/>)。
        /// <para>**这是「count 上钳 8」的唯一判据点**：调用方（宿主运行时）只管把半径内的目标按距离升序排好并报数，
        /// 由本函数同时吃 count 上限与「实际有几个」。拆两处算（调用方 min 一次、规则里再钳一次）就会出现
        /// 「日志说 8、实际打了 4」这类两面口径。</para>
        /// </summary>
        public static int EffectiveCount(int requestedCount, int availableCount)
        {
            int req = ClampCount(requestedCount);
            int avail = availableCount < 0 ? 0 : availableCount;
            return avail < req ? avail : req;
        }

        // ---------------- 开关关断清账（D7：工坊领域改开关型） ----------------

        /// <summary>
        /// <b>开关关断时该不该摘掉本 soul 的重定向档案</b>（D7 工坊领域改开关型，2026-12-07）。
        ///
        /// <para><b>为什么需要判据而不是「关了就直接清」</b>：DamageRedirectRuntime 的档案是
        /// **每 soul 单槽**（后施覆盖先施，G3 定稿），而全库有两条定义会写这一槽：
        /// 荆棘领域（to_enemies）/ 工坊领域（to_buildings）——两条现在都是开关型（荆棘领域 2026-12-21 改开关），
        /// 但仍然共用这一槽（单槽语义未变）：后开的覆盖先开的。
        /// 如果开关关断时无条件清槽，玩家「先开领域 → 再施荆棘领域 → 关领域」这条顺序会把
        /// 荆棘领域那份**仍然有效的**永久重定向一起抹掉（= 关一个技顺手废掉另一个技）。
        /// 所以档案必须自带「谁登记的」身份，只有身份相符才允许摘。</para>
        ///
        /// <para><b>空身份为什么算相符</b>：空串 / null 只可能来自「登记方没报身份」（历史调用形态）；
        /// 这种档案无人认领，留着的风险是**永不清场**（泄漏 > 误清），且单槽语义下它迟早被下一次登记覆盖，
        /// 故按相符处理（清掉）。当前源码里全部登记点都报身份，空身份路径只剩防御意义。</para>
        /// </summary>
        /// <param name="profileSkillId">档案登记时记下的技能 id（可为空）。</param>
        /// <param name="closingSkillId">本次被关断的开关技 id（空 = 没有可关的东西 ⇒ 不清）。</param>
        public static bool ShouldClearOnToggleOff(string profileSkillId, string closingSkillId)
        {
            if (string.IsNullOrEmpty(closingSkillId)) return false;
            if (string.IsNullOrEmpty(profileSkillId)) return true;
            return string.Equals(profileSkillId, closingSkillId, StringComparison.Ordinal);
        }

        // ---------------- 皮肤归属（避免「领域自带法阵 + 重定向法阵」叠两圈） ----------------

        /// <summary>
        /// 登记伤害重定向档案时**要不要另建 <c>DdDamageRedirectAura</c> 那圈法阵**（尘 2026-12-21 拍板：
        /// 荆棘领域与工坊领域一样改走 toggle 基础设施 ⇒ 两者同族，必须同一判据）。
        ///
        /// <para><b>为什么 <c>persistent_zone</c> 不建</b>：领域投送（<c>delivery.Kind == PersistentZone</c>）
        /// 自带 DdPersistentZone 的领域法阵（<c>ZoneCircleVfx</c> + 边界环），档案皮肤再建一圈就是**叠两圈**
        /// （两个不同半径的圆同时挂身上，且关断时两套清理各走各的）。
        /// 内置两条 damage_redirect 定义（<c>W12_A09a</c> 荆棘领域 / <c>W16_A08a</c> 工坊领域）在改开关型后
        /// 都是 persistent_zone + toggle_origin=1 ⇒ 判据用**投送形态**这一维即可覆盖（不再叠「是不是 toggle」第二维，
        /// 免得以后工坊自建「非开关的持久领域 + 重定向」漏掉本判据）。</para>
        ///
        /// <para><b>档案照登记、照清</b>：本判据只管**皮肤**。伤害分流（<see cref="ShouldClearOnToggleOff"/> /
        /// <see cref="ResolveSplit"/>）与开关关断清账（<c>DamageRedirectRuntime.ClearFor</c>）一律不受影响 ——
        /// 开关载体的用法是「开=登记 / 关=按身份摘」，与皮肤是谁画的无绑定。</para>
        /// </summary>
        /// <param name="deliveryKind">本次施放的投送形态（取 <c>plan.Delivery.Kind</c>）。</param>
        /// <returns>true = 没有领域法阵可借 ⇒ 由重定向皮肤自己画一圈；false = 领域自带法阵 ⇒ 不另建。</returns>
        public static bool ShouldSpawnAura(SkillDelivery deliveryKind)
        {
            return deliveryKind != SkillDelivery.PersistentZone;
        }

        // ---------------- 方向词表解析 ----------------

        /// <summary>`redirect_mode` 解析（大小写不敏感；词表外给错，不静默回落——落错方向会把「打怪」变成「拆家」）。</summary>
        public static bool TryParseAim(string raw, out RedirectAim aim, out string error)
        {
            aim = RedirectAim.ToEnemies;
            error = null;
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (s == ToEnemiesWire)
            {
                aim = RedirectAim.ToEnemies;
                return true;
            }
            if (s == ToBuildingsWire)
            {
                aim = RedirectAim.ToBuildings;
                return true;
            }
            error = "取值 '" + raw + "' 非法（合法值：" + AimWireList + "）";
            return false;
        }

        /// <summary>方向 → wire 名（日志 / 编辑器回显 / 外放 schema 共用）。</summary>
        public static string ToWire(RedirectAim aim)
        {
            return aim == RedirectAim.ToBuildings ? ToBuildingsWire : ToEnemiesWire;
        }

        // ---------------- 核心：均分口径的分配算术 ----------------

        /// <summary>
        /// **本片的核心算式**（片 4c-1「伤害均分」/ 待办 #18：推翻 R3 的 A3「吃满」口径）。
        ///
        /// <para><b>均分口径（4c-1 已裁决）</b>：<c>PerTargetFull = total × ratio ÷ count</c>，转移总量恒为
        /// <c>total × ratio</c>。因此被 1 只怪围 = 反伤 60（每只 60）、被 4 只围仍是合计 60（每只 15），
        /// 总量不再随目标数线性放大（旧口径 4 只 = 240，被围越多反而越赚）。</para>
        ///
        /// <para><b>自身承受</b>（必须与均分同批改，否则自己从 40 变 85）：</para>
        /// <list type="bullet">
        /// <item><see cref="RedirectAim.ToEnemies"/>：恒 <c>total × (1 − ratio)</c>，**由 effRatio 直算、不从 perTarget 反推**——怪少也不返还（规格 G1 明文）。</item>
        /// <item><see cref="RedirectAim.ToBuildings"/>：<c>total × self_take_pct</c>（缺省 0 = 全额转嫁）。</item>
        /// </list>
        ///
        /// <para><b>count = 0 除零守卫（C16）</b>：半径内没有合格目标 ⇒ <c>count = 0</c>，此时**显式**
        /// <c>PerTargetFull = 0</c>（不是 <c>÷0</c> 得到的 +∞/NaN，那会污染下游日志与伤害）。自身照上面的公式算：
        /// 怪变体仍吃 <c>total × (1 − ratio)</c>（G1_ZeroEnemies），建筑变体吃满 total（G2 护栏：
        /// 建筑变体的 ratio 归 0 且自留比例被推翻——**不能因为「房子都拆光了」就白免伤**）。
        ///
        /// <para><b>NaN 口径</b>：<paramref name="totalDamage"/> 非有限或 ≤0 ⇒ 返回
        /// <see cref="DamageRedirectSplit.None"/>（全 0，本次不重定向）；ratio 是 NaN ⇒ 走
        /// <see cref="ClampRatio"/> 落到 0（同样「不重定向」，自己全吃）。
        /// 为什么不按字面「NaN ⇒ 全 0」实现：全 0 的 SelfDamage 会让调用方把自身伤害缩成 0
        /// （= 白送全额免伤），与同一条规格里「不重定向」的意图相反——这里按**意图**落地，并用测试锁住安全带。</para>
        /// </summary>
        /// <param name="totalDamage">本次受击的（减伤后、护盾前的）总伤害。</param>
        /// <param name="ratio">作者写的转移比例（未钳制）。</param>
        /// <param name="selfTakePct">作者写的自留比例（未钳制；只有建筑变体消费）。</param>
        /// <param name="targetCount">**实际会挨到的目标数**（调用方先过 <see cref="EffectiveCount"/>）；0 = 一个都没有。</param>
        /// <param name="hasAnyTarget">半径内是否至少有一个合格目标（建筑变体的护栏判据）。</param>
        /// <param name="aim">方向。**缺省 = 分给怪**，这样规格里写的五参调用形式（不带方向）语义即「荆棘领域」。</param>
        public static DamageRedirectSplit ResolveSplit(
            float totalDamage,
            float ratio,
            float selfTakePct,
            int targetCount,
            bool hasAnyTarget,
            RedirectAim aim = RedirectAim.ToEnemies)
        {
            if (!IsPositiveFinite(totalDamage)) return DamageRedirectSplit.None;

            float effRatio = ClampRatio(ratio);
            bool blockedByNoTarget = aim == RedirectAim.ToBuildings && !hasAnyTarget;
            if (blockedByNoTarget) effRatio = 0f;

            int count = hasAnyTarget ? ClampCount(targetCount) : 0;
            if (blockedByNoTarget) count = 0;

            // 均分（片 4c-1 · 待办 #18）：转移总量恒为 total × ratio，均摊到 count 只目标。
            // count = 0（半径内一个合格目标都没有）⇒ **显式** perTarget = 0，绝不做 ÷0（C16：除零守卫）。
            float perTarget = count > 0 ? totalDamage * effRatio / count : 0f;
            // 每只都吃 0 ⇒ 实际上没人会挨（ratio=0 / 建筑无目标 / NaN 比例三类）：
            // 把目标数一并归零，否则日志会出现「targets=0/3」这种自相矛盾的读数。
            if (perTarget <= 0f) count = 0;
            float self;
            if (aim == RedirectAim.ToBuildings)
            {
                // 建筑变体：自留比例覆盖（不写 = 0 = 全额转嫁）。无目标时上面的 effRatio 已归 0，
                // 但自身仍按 self_take_pct 算——护栏要的是「不白免伤」，不是「强制自留」，
                // 所以这里显式给 0 目标的建筑变体 self = total（见下方分支）。
                self = totalDamage * ClampSelfTakePct(selfTakePct);
                if (blockedByNoTarget) self = totalDamage;
            }
            else
            {
                // 怪变体：恒 1 − ratio（怪少不返还）。**必须从 effRatio 直接算**，不能用 total − perTarget
                // 反推：均分后 perTarget 只有 total×ratio/count，反推会让自身自留从 40 变 85（方向正好反了）。
                self = totalDamage * (1f - effRatio);
            }

            if (self < 0f) self = 0f;

            var split = new DamageRedirectSplit
            {
                SelfDamage = self,
                PerTargetFull = perTarget,
                EffectiveCount = count,
                Redirected = perTarget * count
            };
            return split;
        }

        // ---------------- 参数包（效果块原文 → 运行时快照） ----------------

        private static bool IsPositiveFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v) && v > 0f;
        }
    }

    /// <summary>
    /// C 波 · S4 · C3（伤害重定向）的**效果块参数包**（`redirect_mode` / `ratio` / `radius` / `count` /
    /// `self_take_pct` 五键）。
    ///
    /// <para>与 <see cref="BlinkParams"/> / <see cref="OnLethalParams"/> 同一范式：解析的产物是一份**已钳制的快照**，
    /// 运行时只管用。<b>解析失败给错、不静默改语义</b>：方向写错、数值不是数字都直接报错
    /// （语法层已先硬拒一道，本处是第二道，服务手改 json / 编辑器直构定义）。</para>
    ///
    /// <para>**为什么没有 duration 字段**：规格 §3.3-2 的键集只有五枚（R3 撤过一枚，键数是硬口径）。
    /// 生效时长取投送层 <c>delivery_params.duration</c>（同 C14 <c>ally_damage_share</c> 的单源先例）；
    /// 投送层也没写（如 <c>instant</c>）⇒ 视为**永久**直到被下一次重定向施放覆盖或退出世界
    /// （与 <see cref="BlinkOnHitRuntime"/> / <see cref="DeathWardSaveRuntime"/> 的「0 = 不限时」同口径）。
    /// 这条口径已写入施工报告「偏差与挂账」：数据批若要「领域只在 8 秒内生效」，需要先裁决是否放开
    /// 第六枚键 <c>duration</c>（放开 = 换包边界清单从 5 键变 6 键）。</para>
    /// </summary>
    public sealed class RedirectParams
    {
        public static readonly RedirectParams Default = new RedirectParams();

        /// <summary>方向（<c>redirect_mode</c>；必填，缺省取 <see cref="RedirectAim.ToEnemies"/> 只为「未解析」时不崩）。</summary>
        public RedirectAim Aim = RedirectAim.ToEnemies;

        /// <summary>已钳制的转移比例（<see cref="DamageRedirectRules.ClampRatio"/>）。</summary>
        public float Ratio = DamageRedirectRules.DefaultRatio;

        /// <summary>搜索半径（米；未写 = 缺省，脏值回落缺省）。</summary>
        public float RadiusMeters = DamageRedirectRules.DefaultRadiusMeters;

        /// <summary>已钳制的目标上限（<see cref="DamageRedirectRules.ClampCount"/>）。</summary>
        public int Count = DamageRedirectRules.DefaultCount;

        /// <summary>已钳制的自留比例（只有建筑变体消费）。</summary>
        public float SelfTakePct = DamageRedirectRules.MinSelfTakePct;

        /// <summary>
        /// 从效果块参数里解析五键。**方向是硬必需键**（缺 = 不知道分给谁）；
        /// 其余四键缺省即「合法默认」，不落键。
        /// </summary>
        public static bool TryParse(SkillParamMap map, out RedirectParams parsed, out string error)
        {
            parsed = Default;
            error = null;

            string modeRaw = map != null ? map.GetRaw(DamageRedirectRules.RedirectModeKey) : null;
            if (string.IsNullOrEmpty((modeRaw ?? "").Trim()))
            {
                error = DamageRedirectRules.RedirectModeKey + " 未声明（必填：伤害分给怪还是转给建筑，合法值："
                        + DamageRedirectRules.AimWireList + "）";
                return false;
            }
            RedirectAim aim;
            if (!DamageRedirectRules.TryParseAim(modeRaw, out aim, out error))
            {
                error = DamageRedirectRules.RedirectModeKey + " " + error;
                return false;
            }
            var p = new RedirectParams { Aim = aim };

            if (map != null && map.Has(DamageRedirectRules.RatioKey))
            {
                float raw;
                if (!map.TryGetFloat(DamageRedirectRules.RatioKey, out raw))
                {
                    error = DamageRedirectRules.RatioKey + " 的取值 '"
                            + map.GetRaw(DamageRedirectRules.RatioKey) + "' 不是数字";
                    return false;
                }
                p.Ratio = DamageRedirectRules.ClampRatio(raw);
            }

            if (map != null && map.Has(DamageRedirectRules.RadiusKey))
            {
                float raw;
                if (!map.TryGetFloat(DamageRedirectRules.RadiusKey, out raw))
                {
                    error = DamageRedirectRules.RadiusKey + " 的取值 '"
                            + map.GetRaw(DamageRedirectRules.RadiusKey) + "' 不是数字";
                    return false;
                }
                // 半径不做上钳（与 damage/cleanse 的 radius 同口径：语法层只管 >0），脏值回落缺省
                p.RadiusMeters = (float.IsNaN(raw) || float.IsInfinity(raw) || raw <= 0f)
                    ? DamageRedirectRules.DefaultRadiusMeters
                    : raw;
            }

            if (map != null && map.Has(DamageRedirectRules.CountKey))
            {
                float raw;
                if (!map.TryGetFloat(DamageRedirectRules.CountKey, out raw))
                {
                    error = DamageRedirectRules.CountKey + " 的取值 '"
                            + map.GetRaw(DamageRedirectRules.CountKey) + "' 不是整数";
                    return false;
                }
                p.Count = DamageRedirectRules.ClampCount((int)Math.Round(raw));
            }

            if (map != null && map.Has(DamageRedirectRules.SelfTakePctKey))
            {
                float raw;
                if (!map.TryGetFloat(DamageRedirectRules.SelfTakePctKey, out raw))
                {
                    error = DamageRedirectRules.SelfTakePctKey + " 的取值 '"
                            + map.GetRaw(DamageRedirectRules.SelfTakePctKey) + "' 不是数字";
                    return false;
                }
                p.SelfTakePct = DamageRedirectRules.ClampSelfTakePct(raw);
            }

            parsed = p;
            return true;
        }
    }
}
