using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 真身攻击模板（P1 · Core 纯逻辑：**零 UnityEngine / 零 BepInEx / 零 Random / 零 try-catch**）
    //
    // 规格真源：`.scratch/truebody-v1/attack-template-spec.md`
    //   §三「技术方案」= 取招与判定的数据来源；§四「数据结构」= 本文件；§五「按键映射」= ResolveForSlot。
    //
    // 分工（本文件只做最左一段，绝不越界）：
    //   P1（本文件）  纯数据 + 纯判据，离线 xUnit 可全测；
    //   P2（宿主）    从 prefab 枚举武器池 → 本结构体；Clone `Attack` + `StartWithoutAnimation`；动画驱动；
    //   P3（宿主）    伤害接入（我方公式替换）；
    //   P4（宿主）    `TrueBodyInput` 改造 / 旧按键映射退役 / HUD 槽位。
    //   ⇒ 本文件**不碰** prefab、不碰 Unity、不碰 `Attack` 类、不写探针。
    //
    // 端内实测三条铁律（2026-12-07 探针 `dd_atkranges`，装机 `1590d756`，直接决定本文件形状）：
    //   ① 所有怪的 `m_secondaryAttack` 都是未配置默认值（`anim=""` / `range=1.5` / `rayW=0`）
    //      ⇒ 枚举**只读 `m_attack`**，本文件也不提供 Secondary 维度（副手概念在本改造里不存在）；
    //   ② `m_attackOriginJoint` 全为 none ⇒ 出手点 = 玩家 transform，本文件不承载骨骼字段；
    //   ③ `chain` 全 0、`rand` 只有 gd_king stomp = 2 ⇒ 动画展开规则保持最简（见 ExpandAnimationAt）。
    //   ★B14 订正注（2026-12-19）：旧铁律②只对 22 兽成立；Boss 池已失真——S06 `SeekerQueen_Spit`
    //     `m_attackOriginJoint = "PukePoint"`（probe_a3 第一手，S03/S06/S07 共 22 条招唯一非空）。
    //     玩家真身走原版 `Attack.GetAttackOrigin` 时从 m_visual 搜不到挂在玩家根下的克隆体骨骼 ⇒ NRE；
    //     已由 Core `TrueFormAttackOriginRules`（窄门三态）＋宿主 `src/TrueFormAttackOriginPatch.cs` 兜住。
    //     原文铁律②一字不动，仅块尾追加本注。
    //
    // 判定几何的真实口径（反编译 `Attack.cs`，本文件所有注释里的行号指该文件）：
    //   攻击原点 = `GetAttackOrigin()` + up×height + forward×range + right×offset（:825）
    //   ⇒ **range 是「判定中心前移量」，不是射程上限**；近战扇形半角 = angle/2（:1253），
    //     命中球半径 = rayWidth（SphereCast :1275 / 细线分支 Raycast :1273 / Area 的 OverlapSphere :1063）。
    // ============================================================================================

    // 反编译 `Attack.cs:28-36` 的**真实枚举顺序**（原样镜像，禁按"直觉顺序"重排）：
    //     public enum AttackType { Horizontal, Vertical, Projectile, None, Area, TriggerProjectile }
    // 特别注意与常见误记的两处差异：
    //   · `Projectile` 是 **2**、`None` 是 **3**（不是 None 打头）；
    //   · 末尾还有第 6 个成员 `TriggerProjectile = 5`，它在整个 `Attack.cs` 里**零消费**
    //     （只有声明，没有任何 switch/if 分支读它）⇒ 见到 5 号值按"未实现"对待，别当投射物。
    /// <summary>`Attack.AttackType` 的镜像常量（Core 不能引用 Unity 程序集，故用 int + 常量表达）。</summary>
    public static class MonsterAttackKind
    {
        /// <summary>横扫（走 DoMeleeAttack；扇形 + 球扫）。</summary>
        public const int Horizontal = 0;
        /// <summary>竖劈（同上，仅动作方向不同）。</summary>
        public const int Vertical = 1;
        /// <summary>投射物（走 ProjectileAttackTriggered；须 `m_attackProjectile` 非空才有东西可发射）。</summary>
        public const int Projectile = 2;
        /// <summary>非攻击动作（走 DoNonAttack：采集/开箱一类的"有动作无伤害"）。</summary>
        public const int None = 3;
        /// <summary>范围爆（走 DoAreaAttack：以原点为球心、rayWidth 为半径的 OverlapSphere）。</summary>
        public const int Area = 4;
        /// <summary>声明存在但原版零消费（`Attack.cs` 内无任何分支读取）。</summary>
        public const int TriggerProjectile = 5;

        /// <summary>该 kind 是否按"发射投射物"处理（2 号；5 号刻意**不**算，原版没实现）。</summary>
        public static bool IsProjectileKind(int attackType)
        {
            return attackType == Projectile;
        }

        /// <summary>
        /// 近战/范围类（Horizontal / Vertical / Area）：原版走 DoMeleeAttack / DoAreaAttack，在本机对每个目标
        /// 调 Character.Damage 结算。联机表现 C · Boss 真身视觉补充批的「命中火花」远端同步只认这一类。
        /// </summary>
        public static bool IsMeleeOrAreaKind(int attackType)
        {
            return attackType == Horizontal || attackType == Vertical || attackType == Area;
        }

        /// <summary>
        /// kind 的 wire 名，仅用于**只读探针/日志回显**（禁写成数据格式灌进四表/内置库）：
        /// <c>horizontal</c> / <c>vertical</c> / <c>projectile</c> / <c>none</c> / <c>area</c> /
        /// <c>trigger_projectile</c> / 未知值原样回 <c>type:N</c>。
        /// 端内验"招数与几何对不对"时，日志里这一列能一眼分开"取错武器"与"几何取错字段"。
        /// </summary>
        public static string ToWire(int attackType)
        {
            switch (attackType)
            {
                case Horizontal: return "horizontal";
                case Vertical: return "vertical";
                case Projectile: return "projectile";
                case None: return "none";
                case Area: return "area";
                case TriggerProjectile: return "trigger_projectile";
                default: return "type:" + attackType.ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    /// <summary>
    /// 武器池来源（**原版 `Humanoid.GiveDefaultItems` 的六档 + unarmed 兜底**，`Humanoid.cs:183-250`）。
    ///
    /// <para>原版是**叠加**而非择一：先给 `m_defaultItems` 全部，再按「盾 → 武器 → 甲 → 套装 → 杂项」的顺序
    /// 各追加一件/一套/若干件。故本枚举的成员含义 = 「一档字段」，枚举顺序由
    /// <see cref="MonsterAttackTemplateRules.ResolvePoolSources"/> 决定（= 原版执行顺序 = 「第 N 招」的稳定编号）。</para>
    ///
    /// <para>每档取多少件（宿主按此机械执行，不得自行发挥）：</para>
    /// <list type="bullet">
    /// <item>`DefaultItems`：`m_defaultItems` **全部**；</item>
    /// <item>`RandomShield` / `RandomWeapon` / `RandomArmor`：原版 `Random.Range(0, len)` 取 **1 件** ⇒ 取 **索引 0**（确定性）；</item>
    /// <item>`RandomSet`：`m_randomSets[0].m_items` **全部**（只取第一套）；</item>
    /// <item>`RandomItem`：`m_randomItems[].m_prefab` **全部**（**不判 `m_chance`**，理由见 ResolvePoolSources 注释）；</item>
    /// <item>`UnarmedWeapon`：`m_unarmedWeapon` 单件（六档全空时的兜底）。</item>
    /// </list>
    ///
    /// <para>端内取证（2026-12-07 `dd_atkflags all`，装机 `1590d756`）：Troll 的 `m_defaultItems` 为空、命中
    /// `randomSets[0].m_items`（3 招）；Wolf / Deathsquito / gd_king / FrozenKing_p3 命中 `m_defaultItems`；
    /// **B10 骷髅三处（default/randomSet/unarmed）全空 ⇒ 旧「择一」逻辑读出「武器池为空」**，而原版骷髅
    /// 明明持械 —— 那批武器只能来自本次新增的 `m_randomWeapon`（或 shield/armor/items）档。</para>
    ///
    /// <para>**声明顺序 ≠ 枚举顺序**：前三个成员沿用历史数值（已有日志/脚本里出现的名字与数字不动），
    /// 新成员追加在后。别按声明顺序推断入池顺序 —— 那是 ResolvePoolSources 的事。</para>
    /// </summary>
    public enum WeaponPoolSource
    {
        /// <summary>`m_defaultItems`（主列表，全部枚举）。</summary>
        DefaultItems = 0,

        /// <summary>`m_randomSets[0].m_items`（**只取第一套**：多套会在每次变身时换招，破坏按键肌肉记忆）。</summary>
        RandomSet = 1,

        /// <summary>`m_unarmedWeapon`（六档全空时的兜底；怪物几乎都有隐形武器，故极少命中）。</summary>
        UnarmedWeapon = 2,

        /// <summary>`m_randomShield[0]`（原版从盾档随机取 1 件；我们取索引 0 保确定性）。</summary>
        RandomShield = 3,

        /// <summary>`m_randomWeapon[0]`（同上：原版随机取 1 件，我们取索引 0）。B10 骷髅的三个旧档全空 ⇒ 武器只可能出自本档或 shield/armor/items。</summary>
        RandomWeapon = 4,

        /// <summary>`m_randomArmor[0]`（同上；甲/帽多半无 `m_attack`，会被「无招」过滤掉，属正常）。</summary>
        RandomArmor = 5,

        /// <summary>`m_randomItems[].m_prefab` **全部**（不判 chance、不按 itemType 去重）。</summary>
        RandomItem = 6
    }

    /// <summary>
    /// 「七处武器池字段各自是否非空」的**入参集合**（宿主从 prefab 读出事实，Core 判语义）。
    /// <para>为何用 `[Flags]` 而不是 `bool[]` / 七个 bool 参数：调用点能自解释（
    /// `WeaponPoolTier.RandomWeapon | WeaponPoolTier.RandomItems`），不依赖位置，漏写某档也不会静默错位。</para>
    /// <para>与 <see cref="WeaponPoolSource"/> 一一对应（`RandomSets` ↔ `RandomSet`，差一个 s 是历史命名），
    /// 但两者作用不同：本类型 = **你查到了什么**；Source = **该去哪档取件**。</para>
    /// </summary>
    [Flags]
    public enum WeaponPoolTier
    {
        /// <summary>七处全空（读不出任何来源）。</summary>
        None = 0,

        /// <summary>`m_defaultItems.Length &gt; 0`。</summary>
        DefaultItems = 1 << 0,

        /// <summary>`m_randomShield.Length &gt; 0`。</summary>
        RandomShield = 1 << 1,

        /// <summary>`m_randomWeapon.Length &gt; 0`。</summary>
        RandomWeapon = 1 << 2,

        /// <summary>`m_randomArmor.Length &gt; 0`。</summary>
        RandomArmor = 1 << 3,

        /// <summary>`m_randomSets.Length &gt; 0` 且「第一套」有条目（与 `WeaponPoolSource.RandomSet` 同口径）。</summary>
        RandomSets = 1 << 4,

        /// <summary>`m_randomItems.Length &gt; 0`。</summary>
        RandomItems = 1 << 5,

        /// <summary>`m_unarmedWeapon != null`。</summary>
        UnarmedWeapon = 1 << 6
    }

    /// <summary>
    /// 一条"怪物招"的**纯数据快照**（值类型，可随意复制/缓存；宿主持有 Unity 引用是另一层的事）。
    /// <para>字段全部来自该武器 `m_shared.m_attack`（**只读 `m_attack`，永不读 `m_secondaryAttack`**，
    /// 因为实测副手全是未配置默认值）。`SourceName` 是怪物那件隐形武器的名字，只用于日志与排序核对。</para>
    /// <para>构造会做**最小归一化**（null → 空串、负数层数/序号 → 0），但**不动任何几何数值**：
    /// 数值病态（如 range 为负）要如实留痕给 P2 日志，静默改写会让"为什么判定歪了"无从追查。</para>
    /// </summary>
    public readonly struct MonsterAttackTemplate
    {
        /// <summary>武器名（怪物那件隐形武器），仅日志/排序核对用。</summary>
        public readonly string SourceName;

        /// <summary>在武器池中的顺序（0 基；与 <see cref="MonsterAttackTemplateRules.ResolveForSlot"/> 的 slot 编号一致）。</summary>
        public readonly int Index;

        /// <summary>原始 `m_attackAnimation`（**未展开**，连段/随机后缀由 ExpandAnimationAt 追加）。</summary>
        public readonly string AnimationBase;

        /// <summary>`m_attackRange`：判定中心前移量（米），不是射程上限；Area/Projectile 型不靠它决定距离。</summary>
        public readonly float Range;

        /// <summary>`m_attackHeight`：出手点抬高（米）。</summary>
        public readonly float Height;

        /// <summary>`m_attackAngle`：扇形**全角**（度）。近战判定用半角 = 本值/2。</summary>
        public readonly float Angle;

        /// <summary>`m_attackRayWidth`：判定球半径（米）；**0 = 细线**（原版走 Physics.Raycast 分支）。</summary>
        public readonly float RayWidth;

        /// <summary>该招有没有投射物 prefab（宿主传 `m_attackProjectile != null`；**不是** `AttackType == Projectile`）。</summary>
        public readonly bool IsProjectile;

        /// <summary>对应 `m_attackType`，取值见 <see cref="MonsterAttackKind"/>。</summary>
        public readonly int AttackType;

        /// <summary>`m_attackChainLevels`：连段层数（实测全 0；&gt;1 时动画名追加"0"，见 ExpandAnimationAt）。</summary>
        public readonly int ChainLevels;

        /// <summary>`m_attackRandomAnimations`：随机变体数（实测仅 gd_king stomp = 2；&gt;=2 时动画名追加 0..n-1）。</summary>
        public readonly int RandomAnimations;

        /// <summary>无连段/无随机变体的常见形态（chain=0、rand=0）。</summary>
        public MonsterAttackTemplate(string sourceName, int index, string animationBase,
            float range, float height, float angle, float rayWidth, bool isProjectile, int attackType)
            : this(sourceName, index, animationBase, range, height, angle, rayWidth, isProjectile, attackType, 0, 0)
        {
        }

        public MonsterAttackTemplate(string sourceName, int index, string animationBase,
            float range, float height, float angle, float rayWidth, bool isProjectile, int attackType,
            int chainLevels, int randomAnimations)
        {
            SourceName = (sourceName ?? string.Empty).Trim();
            Index = index < 0 ? 0 : index;
            AnimationBase = (animationBase ?? string.Empty).Trim();
            Range = range;
            Height = height;
            Angle = angle;
            RayWidth = rayWidth;
            IsProjectile = isProjectile;
            AttackType = attackType;
            ChainLevels = chainLevels < 0 ? 0 : chainLevels;
            RandomAnimations = randomAnimations < 0 ? 0 : randomAnimations;
        }

        /// <summary>单行日志形态（P2 端内验时直接打进 Log：招数、几何、kind 一眼可读）。</summary>
        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0}#{1} anim={2} kind={3} r={4:0.###} h={5:0.###} a={6:0.###} w={7:0.###} proj={8} chain={9} rand={10}",
                SourceName, Index, AnimationBase, MonsterAttackKind.ToWire(AttackType),
                Range, Height, Angle, RayWidth, IsProjectile ? 1 : 0, ChainLevels, RandomAnimations);
        }
    }

    /// <summary>
    /// 真身攻击模板的**唯一判据真源**（纯函数；宿主与 xUnit 共用同一份，禁第二份判据）。
    /// 本类只吃"宿主已从 prefab 读出来的事实"，不查表、不读时钟、无副作用、零异常。
    /// </summary>
    public static class MonsterAttackTemplateRules
    {
        /// <summary>
        /// 招池下标上限（容量）＝ 12（BA2 · T-B02）：8 个按键槽（左键 + 右键 + 槽 1-6，规格 §五）
        /// 之外给轮播池留 4 个余量下标（8..11，仅轮播游标可达、不由按键映射）。治理后最大 Boss 池
        /// S07/S08 均为 7 条，旧值 8 已无余量；本常量是「槽位/池下标越界」唯一真源。
        /// </summary>
        public const int MaxSlotCount = 12;

        /// <summary>槽 1 对应的招下标（左键 = 0、右键 = 1、槽 1 = 2 …槽 6 = 7，即按下标恒等映射）。</summary>
        public const int FirstSlotAttackIndex = 2;

        /// <summary>
        /// 有效招判定（唯一硬门）：**动画名非空白**。
        ///
        /// 为什么只此一条、其他字段一律不设门（逐项给出反例，防后人"顺手加个 range&gt;0"）：
        /// · 原版自己的准入就是这一条：`Attack.Start` 开头 `if (m_attackAnimation == "") return false;`（:358）。
        ///   而 P2 用的 `StartWithoutAnimation` 虽没有这条检查，但动画名同时是"给克隆体打 trigger"的**唯一键**：
        ///   名为空 ⇒ 没有任何动作可播 ⇒ 只剩"按键即静默出伤"，对玩家就是死键。
        /// · 本判据比原版**更严一格**（Null/空白也算无效）：原版只比空串，纯空格能过；而原版 prefab 里
        ///   不存在空白动画名，把空白判死只会在病态数据上多挡一次，不会误伤真招。
        /// · `Range`：**不能**当门。FrozenKing 的 `punch_aoe` 是 `range=0` 但 `rayWidth=8.5` 的 Area 招——
        ///   Area 走 `OverlapSphere(origin, rayWidth)`（:1063），range 只决定球心前移多远，0 完全正常。
        /// · `Height`：0 是平地出手的常态；`Angle`：原版只对 `angle < 180` 额外做前向 Dot 过滤（:1301），
        ///   角度小 = 窄，不是无效；`RayWidth`：0 明确走**细线 Raycast** 分支（:1273 `if (m_attackRayWidth > 0f)`
        ///   才升级为 SphereCast）⇒ 0 = 精确打击，不是坏数据。
        /// · `IsProjectile`：近战招恒 false，是绝大多数招的常态。
        /// · `AttackType`：`None`(3) 在原版走 `DoNonAttack`（有意义的非伤害动作）；`TriggerProjectile`(5) 零消费
        ///   ⇒ 值本身不能判死。
        /// · `ChainLevels` / `RandomAnimations`：只影响动画名后缀，与几何无关。
        /// · 唯一真正的"数据病态组合"是 `kind == Projectile` 但投射物 prefab 为空（原版 :955 直接
        ///   `Instantiate(attackProjectile, …)` 且**无空守卫**）。它属于原版 prefab 不该出现的组合，
        ///   本判据**刻意不吞**：藏了这一招，端内只会看到"这怪少一招"，反而更难查；留给 P2 日志如实暴露。
        /// </summary>
        public static bool IsUsableAttack(string animationName)
        {
            return !string.IsNullOrWhiteSpace(animationName);
        }

        /// <summary>结构体版有效招判定（等价于 <see cref="IsUsableAttack"/> 作用于 `AnimationBase`）。</summary>
        public static bool IsUsable(in MonsterAttackTemplate template)
        {
            return IsUsableAttack(template.AnimationBase);
        }

        /// <summary>
        /// 该招的动画变体数：无效招 = 0；连段招（chainLevels&gt;1）= 1（本波只表达第 0 层）；
        /// 随机变体招（randomAnimations&gt;=2）= 该数；其余 = 1。
        /// </summary>
        public static int AnimationVariantCount(in MonsterAttackTemplate template)
        {
            if (!IsUsable(in template)) return 0;
            if (template.ChainLevels > 1) return 1;
            if (template.RandomAnimations >= 2) return template.RandomAnimations;
            return 1;
        }

        /// <summary>
        /// 按原版 `PickAnimation` 规则把 `AnimationBase` 展开成**候选动画名列表**：
        /// <code>
        /// chainLevels &gt; 1        → name + "0"            （连段第 0 层）
        /// 否则 randomAnimations &gt;= 2 → name + 0 .. name + (n-1)（原版 Random.Range(0, n)，:423-426）
        /// 否则                     → name
        /// </code>
        /// **为什么返回列表而不是随机取一个**：Core 层一旦用 `Random`，判据就不可复现、单测只能测分布，
        /// 且宿主将来自己做确定性回放（联机/录像/探针）时会不可控。故：候选由本类产出，**随机交给宿主**；
        /// 宿主热路径建议走 <see cref="AnimationVariantCount"/> + <see cref="ExpandAnimationAt"/>（零分配）。
        /// 前提 = 与反编译 `Attack.cs:411-431` 的 if/else-if **同序**：连段优先于随机（原版就是先判 chain）。
        /// 无效招返回**空列表**（恒有 `Count == 0` ⇔ `IsUsable` 为假，宿主可据此分辨"没动画"）。
        /// </summary>
        public static IReadOnlyList<string> ExpandAnimationCandidates(in MonsterAttackTemplate template)
        {
            int count = AnimationVariantCount(in template);
            if (count <= 0) return Array.Empty<string>();

            var candidates = new List<string>(count);
            for (int i = 0; i < count; i++) candidates.Add(ExpandAnimationAt(in template, i));
            return candidates;
        }

        /// <summary>
        /// 兽真身重做 B3 · 去随机（规格 §2.4 / 口径卡 §三-3）：按 <see cref="ExpandAnimationCandidates"/> 的展开序
        /// 逐个问存在性 <paramref name="hasTrigger"/>，取**第一个真实存在**的候选；一个都不存在（或驱动/克隆体
        /// 不在场、<paramref name="hasTrigger"/> 为 null）⇒ 回落展开序第一个（R-6：保留「trigger 打不出但判定
        /// 照常结算」行为，禁「无驱动就死键」）。无效招返回空串。
        /// <para>为什么不能盲取第一个：部分怪的随机变体展开会算出不存在的名字（S06 `attack_slash` rand=4 展开出
        /// `attack_slash0`，真实是 slash1~4）⇒ 存在性判定自动落到第一个真实存在的；对所有招通用，不做兽特化。</para>
        /// </summary>
        public static string SelectAnimationCandidate(in MonsterAttackTemplate template, Func<string, bool> hasTrigger)
        {
            IReadOnlyList<string> candidates = ExpandAnimationCandidates(in template);
            if (candidates.Count == 0) return string.Empty;
            if (hasTrigger != null)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (hasTrigger(candidates[i])) return candidates[i];
                }
            }
            return candidates[0];
        }

        /// <summary>
        /// 取第 <paramref name="variantIndex"/> 个候选动画名（算术式给出，不分配列表）。
        /// 越界**夹取**而非抛异常：Core 层零异常，宿主随机源即便算错也不该把战斗热路径打断；
        /// 负下标 → 0，超上界 → 末个变体（宿主若真遇到，日志里会显示成固定的那一档，便于发现取模写错）。
        /// 无效招返回 `string.Empty`（不返回 null：宿主打 trigger 前无需再判空）。
        /// </summary>
        public static string ExpandAnimationAt(in MonsterAttackTemplate template, int variantIndex)
        {
            string name = template.AnimationBase;
            if (!IsUsableAttack(name)) return string.Empty;

            // 连段优先（原版 :411 的 if 在 :423 的 else-if 之前）；实测 chain 全 0，这一支今天不生效。
            // 只给"0"是有意的：原版连段靠 previousAttack + 0.2s 时间窗推进层数（:413-421），
            // 而本改造一次按键 = 一次独立出招，没有跨按键的连段阶梯 ⇒ 恒取第 0 层才是"第一击"的忠实复刻。
            if (template.ChainLevels > 1) return name + "0";

            if (template.RandomAnimations >= 2)
            {
                int index = variantIndex;
                if (index < 0) index = 0;
                if (index >= template.RandomAnimations) index = template.RandomAnimations - 1;
                return name + index.ToString(CultureInfo.InvariantCulture);
            }

            return name;
        }

        /// <summary>
        /// 按键 → 第 N 招（规格 §五：怪物有几招就几招，不补不凑）：
        /// <code>
        /// slotIndex 0 → 第 0 招（左键）   1 → 第 1 招（右键）
        ///           2 → 槽 1（第 2 招）   … 7 → 槽 6（第 7 招）
        ///           8..11 → 池余量下标（仅轮播游标可达，无按键映射，仍合法）
        /// </code>
        /// 招数不够 / 越界（&lt;0 或 &gt;= <see cref="MaxSlotCount"/>）/ 列表为空 ⇒ 返回 null（HUD 落空态、
        /// 按键无响应）。**前提**：入参必须是宿主已按 <see cref="IsUsable"/> 过滤过的招列表——本函数不再
        /// 二次过滤，否则"第 N 招"的下标会因静默跳项而整体错位（招数与 HUD 槽位必须一一对应）。
        /// </summary>
        public static MonsterAttackTemplate? ResolveForSlot(
            IReadOnlyList<MonsterAttackTemplate> templates, int slotIndex)
        {
            if (templates == null) return null;
            if (slotIndex < 0 || slotIndex >= MaxSlotCount) return null;
            if (slotIndex >= templates.Count) return null;
            return templates[slotIndex];
        }

        /// <summary>
        /// 适用范围门（池门·谓词 A）：**对 22 只在册兽 ＋ 8 只 Boss（S01-S08）生效**。
        /// <para>**BA5（K-B1/K-B13，2026-12-19 尘拍板）放开 Boss**：旧口径「Boss 恒 false（尘 2026-12-07
        /// 拍板：先改非 Boss 单位）」已被 K-B1 推翻——Boss 真身＝左键轮播原生招＋保留的独特招继续占槽键。
        /// 本门只管「用不用怪物池」（①池读取/执行 ②上升沿轮播停用 ③Tick 排队分支 ⑥HUD ⑦探针 ⑧dd_atkflags all
        /// 自动随门接管）；「退役哪个键」由 <see cref="RetiresKey"/>（谓词 B）单独回答，两道门不得混用。</para>
        ///
        /// 判据 = `Classify ∈ {Beast, Boss}` **且** `TrueBodyInputRules` 有该魂的映射。两条缺一不可：
        /// · 只判 `Classify == Beast`（= "B" 前缀）会放进来 **B09/B12/B13/B21/B22/B24** 这 6 只随机池黑名单兽。
        ///   （K11 后随机池黑名单扩为 7 只含 B04，但 B04 仍在真身映射表 ⇒ 仍受本门覆盖；两个「22」别混。）
        ///   它们今天**没有**真身输入映射 ⇒ 真身按键本来就不响应；放行会把"适用范围"与"真身输入是否激活"
        ///   两件事拆成两套口径，P4 退役旧映射时极易踩成"门说该用模板、输入却永不激活"的静默死锁。
        /// · 只判"在映射内"会放进来映射表 30 条里的全部魂——器武魂/辅助武魂若将来进映射表也会被放行，
        ///   必须靠 Classify 把非兽非 Boss 挡死（今天映射表 30 = 22 兽 + 8 Boss，器/辅助不在表内）。
        /// · 于是 30 = 映射表兽段 22（B01–B28 扣 B09/B12/B13/B21/B22/B24 这 6 只无映射兽；
        ///   K11 后 B04 进随机池黑名单但真身映射仍保留 ⇒ 仍是 22 只）＋ Boss 段 8（S01–S08）。
        /// <para>**P4 交接事项（写在这，防后人踩）**：`TrueBodyInputRules` 的兽段映射按规格 §六 要退役。
        /// 退役时必须把这 22 只的集合搬进本判据的显式清单（并同步 xUnit
        /// `AppliesTo_TrueForExactlyTheMappedBeastSouls`），否则 `MappingFor` 恒 null ⇒ 本判据整片返回 false
        /// ⇒ 真身悄悄退回"数据表技能"。Boss 段映射按 Q5 先保留不删（删不删另拍 A8 波）。</para>
        /// <para>魂 id **大小写敏感**（与 `ArchetypeRules.Classify` 的 Ordinal 前缀判定、映射表 Ordinal 字典同口径）：
        /// 仓库里魂 id 一律大写；小写 "b01"/"s01" 既不是 Beast/Boss 也不在表内，返回 false 属正确行为，不做大小写兜底
        /// （兜底会让两套口径分叉）。</para>
        /// </summary>
        public static bool AppliesTo(string soulId)
        {
            if (string.IsNullOrWhiteSpace(soulId)) return false;

            string id = soulId.Trim();
            WuhunArchetype kind = ArchetypeRules.Classify(id, null);
            if (kind != WuhunArchetype.Beast && kind != WuhunArchetype.Boss) return false; // 器/辅助在此挡死
            return TrueBodyInputRules.MappingFor(id) != null;
        }

        /// <summary>
        /// 退役门（谓词 B，BA5 · K-B1/K-B13，规格 §2.1.1）：回答「这个 (魂,键) 是否静默退役 no-op」。
        /// 与 <see cref="AppliesTo"/>（池门）拆成两个谓词——池门管「用不用怪物池」，本门管「退役哪个键」。
        /// <para>口径（与兽波终态逐字一致＋Boss 保留清单）：</para>
        /// <list type="bullet">
        /// <item>**左键（LeftKey）恒 false**：兽/Boss 左键都走轮播，不退役。</item>
        /// <item>**中键（HeavyKey）恒 true**：兽中键退役（兽波终态）；Boss 中键全退役（K-B13「中键全 Boss 无机制保留」）。
        ///   Boss 中键今天绑机制（S02/S03/S08）⇒ 宿主守卫必须在机制优先分支**之前**问本门，否则开门后中键机制仍触发。</item>
        /// <item>**槽键 1-6**：Boss ⇒ 不在 <see cref="BossRetainedMechanicKeys"/> 保留清单即 true（退役键含技能行/缺口位）；
        ///   兽（及其它魂）⇒ 恒 true（兽波槽键全退役终态，零行为变）。</item>
        /// <item>越界键（非左/中/槽 1-6）一律 true（防御；宿主调用点只传合法键）。</item>
        /// </list>
        /// <para>键值单源 <see cref="MonsterAttackTimingRules.LeftKey"/>/<see cref="MonsterAttackTimingRules.HeavyKey"/>
        /// （与宿主 TrueBodyInput 的私有常量同值；Core 不反向依赖宿主）。魂 id 大小写敏感同 AppliesTo。</para>
        /// <para>**消费点（宿主只改两处条件）**：`CastMonsterSkill` 槽键守卫（template ∧ RetiresKey ⇒ no-op，
        /// 保留键落既有机制路由）＋ `CastMonsterAttack` 机制优先分支前守卫（退役键/中键在落任何招之前 no-op）。
        /// `CastTemplateAttack` 的 `if (key != LeftKey) return false;` 原句保留作纵深防御。</para>
        /// </summary>
        public static bool RetiresKey(string soulId, int key)
        {
            if (key == MonsterAttackTimingRules.LeftKey) return false;   // 左键恒轮播（兽+Boss）
            if (key == MonsterAttackTimingRules.HeavyKey) return true;   // 中键恒退役（兽波终态+K-B13）
            if (key < 1 || key > TrueBodyInputRules.MonsterSlotCount) return true; // 越界防御
            if (string.IsNullOrWhiteSpace(soulId)) return true;
            string id = soulId.Trim();
            if (ArchetypeRules.Classify(id, null) == WuhunArchetype.Boss)
                return !BossRetainedMechanicKeys.IsRetained(id, key);
            return true; // 兽（及其它魂）：槽键全退役＝兽波终态逐字一致
        }

        /// <summary>
        /// 该用哪几个来源（**集合判定，非择一**）：按原版 `GiveDefaultItems` 的执行顺序
        /// （default → shield → weapon → armor → sets → items）给出要枚举的档；六档全空时回落 unarmed。
        ///
        /// <para>**为什么必须改**（旧实现 = 择一，已端内撞墙）：`defaultItems` 非空就再也不读随机档 ⇒
        /// 同时带「基础件 + 随机武器」的 prefab 少招；更糟的是只认 default/sets/unarmed 三档 ⇒
        /// **B10 骷髅（`m_randomWeapon` 档）被读成「武器池为空」**（`dd_atkflags all` 实测，22 兽里唯一一只）。</para>
        ///
        /// <para>三条取舍（写在码上，防后人“顺手改回随机/概率”）：</para>
        /// <list type="number">
        /// <item>随机单件档（shield/weapon/armor）原版用 `Random.Range` 取 1 件，且先 `Random.InitState(m_seed)`
        /// 固定种子 ⇒ 同一只怪每次装备确定。我们**不复刻种子**（Core 层零 Random），取 **索引 0**：
        /// 「第 N 招」因此稳定可预期；代价是个别怪可能用到原版那一抽之外的另一件武器。</item>
        /// <item>`m_randomSets` 多套同理只取第一套（多套会在每次变身换招，破坏按键肌肉记忆）。</item>
        /// <item>`m_randomItems` 原版按 `m_chance` 掷骰 + 按 `itemType` 去重后追加；我们**全取**——要的是确定的
        /// 招式集，不是概率分布（掷骰会让同一只怪这次 3 招下次 5 招，HUD 槽位与按键肌肉记忆一起崩）。</item>
        /// </list>
        ///
        /// <para>顺序即编号：列表下标顺序 = 入池顺序 = `MonsterAttackTemplate.Index` 的编号顺序。
        /// 返回的列表**永不为 null**（全空且无 unarmed 时返回空列表，宿主据此报「武器池为空」）。</para>
        /// </summary>
        public static IReadOnlyList<WeaponPoolSource> ResolvePoolSources(WeaponPoolTier tiers)
        {
            var sources = new List<WeaponPoolSource>(4);

            // 顺序逐行对照 `Humanoid.cs:183-250`（盾 → 武器 → 甲 → 套装 → 杂项），禁重排：重排 = 编号变。
            if ((tiers & WeaponPoolTier.DefaultItems) != 0) sources.Add(WeaponPoolSource.DefaultItems);
            if ((tiers & WeaponPoolTier.RandomShield) != 0) sources.Add(WeaponPoolSource.RandomShield);
            if ((tiers & WeaponPoolTier.RandomWeapon) != 0) sources.Add(WeaponPoolSource.RandomWeapon);
            if ((tiers & WeaponPoolTier.RandomArmor) != 0) sources.Add(WeaponPoolSource.RandomArmor);
            if ((tiers & WeaponPoolTier.RandomSets) != 0) sources.Add(WeaponPoolSource.RandomSet);
            if ((tiers & WeaponPoolTier.RandomItems) != 0) sources.Add(WeaponPoolSource.RandomItem);

            // 兜底只在「六档全空」时生效：原版 m_unarmedWeapon 并不属于 GiveDefaultItems，
            // 它是“手上没武器”时的显示件；这里借来做兜底，所以绝不允许与其它档并存（否则白多一件）。
            if (sources.Count == 0 && (tiers & WeaponPoolTier.UnarmedWeapon) != 0)
                sources.Add(WeaponPoolSource.UnarmedWeapon);

            return sources;
        }

        /// <summary>来源的 wire 名（**只读日志/探针回显**用，禁当数据格式灌进四表/内置库）。</summary>
        public static string ToWire(WeaponPoolSource source)
        {
            switch (source)
            {
                case WeaponPoolSource.DefaultItems: return "default";
                case WeaponPoolSource.RandomShield: return "shield";
                case WeaponPoolSource.RandomWeapon: return "weapon";
                case WeaponPoolSource.RandomArmor: return "armor";
                case WeaponPoolSource.RandomSet: return "set";
                case WeaponPoolSource.RandomItem: return "items";
                case WeaponPoolSource.UnarmedWeapon: return "unarmed";
                default: return "src:" + ((int)source).ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>
        /// 来源列表 → 一行可读串（`default+weapon+set`；空列表 → `-`）。
        /// 端内核对「这魂走了哪几档」只看这一列：与旧版单值 `source=` 对比即可发现档位丢失。
        /// </summary>
        public static string DescribeSources(IReadOnlyList<WeaponPoolSource> sources)
        {
            if (sources == null || sources.Count == 0) return "-";
            var sb = new System.Text.StringBuilder(sources.Count * 8);
            for (int i = 0; i < sources.Count; i++)
            {
                if (i > 0) sb.Append('+');
                sb.Append(ToWire(sources[i]));
            }
            return sb.ToString();
        }
    }
}
