using System;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 真身攻击模板 P2 · 时序与按键判据（Core 纯逻辑：零 UnityEngine / 零 BepInEx / 零 Random / 零 try-catch）
    //
    // 为什么另起一个文件而不塞进 MonsterAttackTemplate.cs：
    //   P1 那份是「**有哪几招、长什么样**」的数据快照与有效招判据（已合并、已有测试与源码锁）；
    //   本文件是 P2 新引入的「**什么时候打、冷却多长、哪个键是第几招**」的时序判据。
    //   两者生命周期不同（P3 换伤害时本文件不动），分开后 P2 的判据可以整段被审察与替换，不搅动 P1 的锁。
    //
    // 本文件只回答四个纯问题（全部可离线 xUnit）：
    //   ① 运行时按键（左 -1 / 右 -2 / 槽 1-6）→ 第几招（规格 §五 的槽位口径）；
    //   ② 读到动画长度后，判定要在**动画中点**结算 ⇒ 延迟多少秒（含坏读数回落）；
    //   ③ 该槽位的运行时冷却多长（旧路径的 CD 来自 CSV 行，模板招没有 CSV 行，必须另有单源）；
    //   ④ 提示文案里的「左键 / 右键 / 第 N 招」怎么写（宿主不得自己拼字符串）。
    // ============================================================================================
    public static class MonsterAttackTimingRules
    {
        // ---------- 按键运行时键（与 TrueBodyInput 的 LeftKey / HeavyKey 同值；Core 不能反向依赖宿主，故此处单列） ----------

        /// <summary>左键的运行时键（负键，避开槽 1-6 的正键空间）。</summary>
        public const int LeftKey = -1;

        /// <summary>右键（重击）的运行时键。</summary>
        public const int HeavyKey = -2;

        // ---------- 动画中点延迟（规格 §三「延迟到动画中点 length × 0.5」） ----------

        /// <summary>判定结算点 = 动画长度的这个比例（规格钦定 0.5 = 挥到中点）。</summary>
        public const float MidpointFactor = 0.5f;

        /// <summary>
        /// 测不到动画长度时的**假定动画长度**（秒）。
        /// 取值理由：原版人形/怪物攻击动作的时长实测集中在 0.7–1.3s（这也是 `TrueFormCastAnimRules.MaxLockSeconds`
        /// 取 1.5s 上限的经验来源），取中位 1.0s ⇒ 中点是 0.5s。这个值不是新拍的平衡参数，而是要保证
        /// 「测不到长度」时手感与「测到一条典型长度的招」几乎一致：0.5s 既晚于按键反馈的瞬间（不是按下即出伤），
        /// 又早于绝大多数招挥完的时刻（不会打完动作才掉血）。0.5s 同时还与既有施法链的左键回落 0.45s 同量级，
        /// 玩家在两套动作之间切换时察觉不到节奏差异。
        /// </summary>
        public const float FallbackAttackLengthSeconds = 1.0f;

        /// <summary>
        /// 结算延迟的**下限**（秒）。取 0.05 = `TrueFormCastAnimRules.MinLockSeconds` 的同值：
        /// 低于 50ms 的延迟已经没有「等动作挥出去」的意义（等价于按下即结算），且极短动画（某些 0.1s 的
        /// 抖动动作）算出 0.05s 中点时仍保留一帧以上的视觉进度，不会看起来「没动就掉血」。
        /// </summary>
        public const float MinStrikeDelaySeconds = 0.05f;

        /// <summary>
        /// 结算延迟的**上限**（秒）。取 0.75 = 既有锁窗上限 1.5s 的一半：坏读数（或读到一个超长待机长度）
        /// 最坏只会把判定拖到 0.75s，而不会出现「按了一下，两秒后才掉血」的无法归因延迟。
        /// </summary>
        public const float MaxStrikeDelaySeconds = 0.75f;

        /// <summary>
        /// 测不到长度时的**结算延迟**（秒）= 假定长度 × 中点比例 = 0.5s（推导值，禁写第二份字面量）。
        /// </summary>
        public static float FallbackStrikeDelaySeconds
        {
            get { return ResolveStrikeDelaySeconds(0f); }
        }

        // ---------- B7（规格 §2.5 · K6/K8/T-08/O-06/O-07/O-08/O-22）----------

        /// <summary>
        /// 在飞模板招上限（T-08 重议：4 → 8）。B5 把这两个常量留到 B7 统一重议，宿主只许引用本常量（禁第二份字面量）。
        /// 依据：多段招一次排 3 段＋安全阀强制解锁后再按可能叠到 6 条；8 给足余量而仍有可解释硬上限。
        /// </summary>
        public const int MaxPendingAttacks = 8;

        /// <summary>绝对丢弃上限在锁窗上限之上的余量（秒）：T-08 明定「HardDropSeconds = MaxLockSeconds + 0.5」。</summary>
        public const float HardDropGraceSeconds = 0.5f;

        /// <summary>
        /// 绝对丢弃上限（秒）= TrueFormCastAnimRules.MaxLockSeconds + HardDropGraceSeconds = 10.5（派生单源，禁第二份字面量）。
        /// 旧值 2.5s 短于最长招 6.333s ⇒ 长招后段命中事件被硬丢（既有缺陷）；抬到 MaxLockSeconds+0.5 覆盖全部 62 条的命中事件时刻
        /// （最晚事件 3.072s / 最长 clip 6.333s / B23 吐息墙钟 8.571s 均小于 10.5）。**随 B23 阈值修复（Max 8.0→10.0）自动随动**。
        /// </summary>
        public const float HardDropSeconds = TrueFormCastAnimRules.MaxLockSeconds + HardDropGraceSeconds;

        /// <summary>原版 `CharacterAnimEvent` 的两个命中事件函数名（反编译证明两个方法体都调 `m_character.OnAttackTrigger()`）。</summary>
        public const string HitEventFunctionHit = "Hit";

        /// <summary>同 <see cref="HitEventFunctionHit"/>：另一个原版命中事件函数名。</summary>
        public const string HitEventFunctionOnAttackTrigger = "OnAttackTrigger";

        /// <summary>函数名是不是原版命中事件（`Hit` 或 `OnAttackTrigger`，Ordinal 精确匹配；空/其它一律 false）。</summary>
        public static bool IsHitEventFunctionName(string functionName)
        {
            if (string.IsNullOrEmpty(functionName)) return false;
            return string.Equals(functionName, HitEventFunctionHit, StringComparison.Ordinal)
                || string.Equals(functionName, HitEventFunctionOnAttackTrigger, StringComparison.Ordinal);
        }

        /// <summary>
        /// B7（O-08）：该 kind 的招是否**结算伤害**（与反编译 `Attack.OnAttackTrigger` 的 switch 同口径）：
        /// Horizontal / Vertical → DoMeleeAttack；Area → DoAreaAttack；Projectile → ProjectileAttackTriggered；
        /// **None → DoNonAttack（无伤）；TriggerProjectile(5) 原版零消费（无分支）⇒ 不结算；未知值同原版无分支 ⇒ 不结算**。
        /// 非攻击动作的 clip 也可能带 `Hit` 事件（B06#1 的 Rawr），所以必须先判 kind，不是见 Hit 就排伤害。
        /// </summary>
        public static bool AttackKindSettlesDamage(int attackKind)
        {
            return attackKind == MonsterAttackKind.Horizontal
                || attackKind == MonsterAttackKind.Vertical
                || attackKind == MonsterAttackKind.Area
                || attackKind == MonsterAttackKind.Projectile;
        }

        /// <summary>
        /// B7（K8）：把动画 clip 事件表转成**命中比例列表**（`event.time / clipLength`，只取函数名 ∈ {Hit, OnAttackTrigger}
        /// 且时刻有限的项，升序）。宿主只负责从 Unity 的 `AnimationClip.events` 抄出时刻与函数名，过滤/比例/排序全在 Core。
        /// 无有效事件 / clipLength 非法 ⇒ 空数组（调用方据此回落旧中点）。
        /// </summary>
        public static float[] ResolveHitEventRatios(float[] eventTimes, string[] functionNames, float clipLength)
        {
            if (eventTimes == null || functionNames == null) return Array.Empty<float>();
            if (float.IsNaN(clipLength) || float.IsInfinity(clipLength) || clipLength <= 0f) return Array.Empty<float>();
            int n = eventTimes.Length < functionNames.Length ? eventTimes.Length : functionNames.Length;
            int count = 0;
            for (int i = 0; i < n; i++)
            {
                if (!IsHitEventFunctionName(functionNames[i])) continue;
                float t = eventTimes[i];
                if (float.IsNaN(t) || float.IsInfinity(t) || t < 0f) continue;
                count++;
            }
            if (count == 0) return Array.Empty<float>();
            float[] ratios = new float[count];
            int k = 0;
            for (int i = 0; i < n; i++)
            {
                if (!IsHitEventFunctionName(functionNames[i])) continue;
                float t = eventTimes[i];
                if (float.IsNaN(t) || float.IsInfinity(t) || t < 0f) continue;
                ratios[k] = t / clipLength;
                k++;
            }
            Array.Sort(ratios);
            return ratios;
        }

        /// <summary>
        /// B7（K8·规格 §2.5 · O-06）：**命中比例版延迟**（新重载）——每段命中事件各算一个延迟秒数。
        /// <list type="number">
        /// <item>速度门/坏值门与 <see cref="TrueFormCastAnimRules.ResolveLockSeconds(float,float,float,out int)"/> **同源**
        /// （宿主禁自判，T-06）：<paramref name="animatorSpeed"/> ≤ `MinTrustedAnimatorSpeed`（含 NaN/Inf）、
        /// 或 <paramref name="measuredLength"/> NaN/Inf/≤0/&gt; `MaxLockSeconds` ⇒ 整次测量作废，回落单段中点（0.5s）；</item>
        /// <item>有有效命中比例 ⇒ `delay_i = clamp(measuredLength × ratio_i, MinStrikeDelaySeconds, measuredLength)`，
        /// **上限按招给 = 实测长度（T-08）**、不再被 0.75s 封顶（那是伤害早到 0.37~1.6s 的直接成因）；</item>
        /// <item>无事件 / 比例全坏值 ⇒ 回落现中点（转调旧签名，复用旧判据单源，不复制公式）。</item>
        /// </list>
        /// </summary>
        public static float[] ResolveStrikeDelaySeconds(float measuredLength, float animatorSpeed, float[] hitRatios)
        {
            bool speedTrusted = !float.IsNaN(animatorSpeed) && !float.IsInfinity(animatorSpeed)
                && animatorSpeed > TrueFormCastAnimRules.MinTrustedAnimatorSpeed;
            bool lengthUsable = !float.IsNaN(measuredLength) && !float.IsInfinity(measuredLength)
                && measuredLength > 0f && measuredLength <= TrueFormCastAnimRules.MaxLockSeconds;
            if (!speedTrusted || !lengthUsable)
            {
                // 整次测量作废 ⇒ 单段回落中点（= 假定长度 1.0s × 0.5 = 0.5s）
                return new[] { ResolveStrikeDelaySeconds(FallbackAttackLengthSeconds) };
            }

            int validCount = 0;
            if (hitRatios != null)
            {
                for (int i = 0; i < hitRatios.Length; i++)
                {
                    float r = hitRatios[i];
                    if (float.IsNaN(r) || float.IsInfinity(r) || r <= 0f) continue;
                    validCount++;
                }
            }
            if (validCount == 0)
            {
                // 无事件/比例全坏值 ⇒ 回落现中点（旧签名旧表不动，L-04）
                return new[] { ResolveStrikeDelaySeconds(measuredLength) };
            }

            float[] ordered = new float[validCount];
            int k = 0;
            for (int i = 0; i < hitRatios.Length; i++)
            {
                float r = hitRatios[i];
                if (float.IsNaN(r) || float.IsInfinity(r) || r <= 0f) continue;
                ordered[k++] = r;
            }
            Array.Sort(ordered);
            float[] delays = new float[ordered.Length];
            for (int i = 0; i < ordered.Length; i++)
            {
                float delay = measuredLength * ordered[i];
                if (delay > measuredLength) delay = measuredLength;   // 上限按招给 = 实测长度（T-08）
                if (delay < MinStrikeDelaySeconds) delay = MinStrikeDelaySeconds;
                delays[i] = delay;
            }
            return delays;
        }

        // ---------- 按键 → 第几招 ----------

        /// <summary>
        /// 运行时按键 → 槽位下标（= 第几招，0 基；规格 §五：左键第 1 招 / 右键第 2 招 / 槽 1-6 第 3-8 招）：
        /// <code>
        /// key = -1（左键） → 0       key = -2（右键） → 1
        /// key = 1 … 6（槽 1-6） → 2 … 7
        /// </code>
        /// 其它值（0 / 越界 / 负数非左右键）→ -1（调用方据此早退，不做任何兜底映射：
        /// 兜底映射会让「按了一个没有意义的键」也放出一招，端内无法归因）。
        /// </summary>
        public static int SlotIndexForKey(int key)
        {
            if (key == LeftKey) return 0;
            if (key == HeavyKey) return 1;
            if (key >= 1 && key <= TrueBodyInputRules.MonsterSlotCount)
                return MonsterAttackTemplateRules.FirstSlotAttackIndex + (key - 1);
            return -1;
        }

        /// <summary>
        /// 槽位下标是否落在合法范围内（0..<see cref="MonsterAttackTemplateRules.MaxSlotCount"/>-1，当前 0..11）：
        /// 0..7 为 8 个按键槽；8..11 为轮播池余量下标（仅游标可达、无按键映射）。
        /// </summary>
        public static bool IsSlotIndex(int slotIndex)
        {
            return slotIndex >= 0 && slotIndex < MonsterAttackTemplateRules.MaxSlotCount;
        }

        /// <summary>
        /// 结算延迟（秒）：<c>clamp(measured × 0.5, 0.05, 0.75)</c>；
        /// 坏读数（&lt;=0 / NaN / Infinity，即「没测到」或「读到待机循环」）→ 假定长度 1.0s 的中点 0.5s。
        /// <para>为什么坏读数**不**回落到 0（= 按下即结算）：那会把「测量失败」变成「判定时机全错」，
        /// 端内只表现为「这个怪的招不掉血/瞬时掉血」，反而更难查；回落到一个典型中点则只是「稍早一点」。</para>
        /// </summary>
        public static float ResolveStrikeDelaySeconds(float measuredLength)
        {
            float length = measuredLength;
            if (float.IsNaN(length) || float.IsInfinity(length) || length <= 0f)
                length = FallbackAttackLengthSeconds;

            float delay = length * MidpointFactor;
            if (delay < MinStrikeDelaySeconds) return MinStrikeDelaySeconds;
            if (delay > MaxStrikeDelaySeconds) return MaxStrikeDelaySeconds;
            return delay;
        }

        // ---------- 冷却 ----------

        /// <summary>
        /// 模板招的运行时冷却（秒）。旧路径的 CD 取自 CSV 行的 `cd`（左/右用固定拍板值），
        /// 模板招**没有** CSV 载体（招式来自怪物 prefab）⇒ 必须在这里给单一来源，否则宿主会各写一份秒数：
        /// <code>
        /// 全部合法槽位（0..MaxSlotCount-1，当前 0..11）→ TrueBodyInputRules.ActionCdLeftSeconds (0.9s)
        /// </code>
        /// B3 / P2=乙（口径卡 §12）：兽真身只剩鼠标左键（中键/槽键已废）⇒ **删掉 slotIndex==1 的 3.0s 重击特例**，
        /// 统一 0.9s。`TrueBodyInputRules.ActionCdHeavySeconds` 常量仍保留（Boss 中键 fixedCd 仍在用，L-05 绿）。
        /// 有 CD 而不是「无 CD」：没有 CD 可以一帧一按地连放，既不像原版（怪物的招之间有动作时间），
        /// 也会让「读池/克隆/排程」在热路径上被无限触发。
        /// 越界槽位 → 0（调用方本就该早退，此处不抛）。
        /// </summary>
        public static float CooldownSecondsForSlot(int slotIndex)
        {
            if (!IsSlotIndex(slotIndex)) return 0f;
            return TrueBodyInputRules.ActionCdLeftSeconds;
        }

        // ---------- 文案（宿主不得自己拼） ----------

        /// <summary>兽真身语境唯一按键的新叫法（P3 候选 A 定稿：「普攻键（鼠标左键，轮播整池）」）。</summary>
        public const string BeastAttackKeyLabel = "普攻键（鼠标左键，轮播整池）";

        /// <summary>
        /// Boss 真身左键语境的新叫法（BA8 · 叫法延伸，规格 §2.4.3）：同一句「普攻键（鼠标左键，轮播整池）」
        /// 延伸到 Boss 左键（轮播整池）。**与兽侧拆成两条常量**（兽波 P4：兽侧「重击键/槽N」整体退役，
        /// Boss 保留槽键仍叫「槽N」、中键退役）——文案各自单源，将来任一侧改字互不连带。
        /// </summary>
        public const string BossAttackKeyLabel = "普攻键（鼠标左键，轮播整池）";

        /// <summary>
        /// 槽位的键位名（提示语用）。B3 / P3（口径卡 §12）：兽真身只剩鼠标左键（中键与槽键已废），
        /// 游标轮播整池 ⇒ 任何合法池下标（0..MaxSlotCount-1，当前 0..11）对应的键都是普攻键；
        /// 越界（&lt;0 或 &gt;= MaxSlotCount）→ `按键`（通用兜底名）。
        /// （旧文案 `左键` / `右键` / `槽 N` 在兽语境整体退役；Boss 文案在 BossMechanicRuntime 单选保留。）
        /// </summary>
        public static string KeyLabel(int slotIndex)
        {
            if (slotIndex >= 0 && slotIndex < MonsterAttackTemplateRules.MaxSlotCount)
                return BeastAttackKeyLabel;
            return "按键";
        }

        /// <summary>
        /// 槽位/池下标对应的招式序数文案：`第 1 招` … `第 12 招`（下标 0..MaxSlotCount-1，
        /// 当前 0..11；越界 → 空串，调用方不会拼出半句话）。
        /// </summary>
        public static string MoveOrdinalText(int slotIndex)
        {
            if (!IsSlotIndex(slotIndex)) return string.Empty;
            return "第 " + (slotIndex + 1).ToString(CultureInfo.InvariantCulture) + " 招";
        }

        /// <summary>
        /// 没有可放招式时的轻提示（宿主原样 ShowMsg）。B3 / P3：游标轮播整池后不再有「第 N 招 / 槽 N」的读法
        /// （展开序下标是池内位置、不是键位槽），整句退役为「没有可用招式」。
        /// </summary>
        public static string NoSuchMoveMessage(int slotIndex)
        {
            return "该武魂真身没有可用招式";
        }
    }
}
