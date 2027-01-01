using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // 兽武魂真身重做 B6 · 元素多分量还原（**唯一真源**，纯 Core 零 UnityEngine / 零 BepInEx / 零 try-catch）
    //
    // 规格真源：`.scratch/mp-a13-keys/spec-truebody-rework-v2.md` §2.6（口径卡 K7）
    //   尘第一口径：「你就是怪物 除了伤害是按你属性走其他的全是怪物的」⇒
    //   **分量比例 / 元素种类是怪物资产的，只有总伤害用玩家属性算**。
    //
    // 缺陷（端内确证 `.scratch/mp-a13-keys/ingame-verify-round1.md` §19；口径卡 §5.2）：
    //   今天 `BeastAttackRuntime.ApplyOurDamage` 取**主伤类型**（8 战斗分量里取数值最大的一个，
    //   同值才按 钝→斩→刺→火→冰→毒→雷→灵魂 先后——见 `SoulWeaponRules.MainDamageType`）⇒
    //   把 12 分量整份替换成「爪伤公式总量按该单一类型写」⇒ **次要元素分量全丢**：
    //     · B23#0 吐息    钝40+火20+毒20 ⇒ 今天只剩钝（火20+毒20 丢）
    //     · B27#0~#4 灰巨人五招 钝+冰40~100 ⇒ 今天只剩钝（冰全丢）
    //     · B20#0 喷吐    钝50+火80       ⇒ 今天只剩火（钝50 丢）
    //   端内日志逐条 `type=主伤(was 主伤)` 把这一缺陷钉死（例：B27 `type=blunt(was blunt)`）。
    //
    // B6 口径（规格 §2.6）：
    //   输入＝原资产 **12 分量**（与 `HitData.DamageTypes` 12 字段 / prefab `m_damages` 12 键一一对应）＋我方总伤害；
    //   输出＝**12 分量**。规则：
    //     ① 取原资产 **> 0 的 8 个战斗分量**（钝/斩/刺/火/冰/毒/雷/灵魂），按各自占「这 8 个之和」的比例
    //        分配我方总量（`m_damage` 通用 / `m_chop` / `m_pickaxe` / `m_nonPlayer` 不参与 B6 的比例）；
    //     ② **全 0 ⇒ 回落单类型**（保留今天的行为：宿主把 `TrueBodyAttackDamageRules.ResolveDamageType`
    //        认不出的主类型回落成该兽 `BeastFormRules.ClawDamageType` 后传进来；未知类型 ⇒ 全 0）；
    //     ③ 浮点余数归**最大分量**（最大分量的份额 = 总量 − 其余分量已分配之和）⇒ 各分量之和在 float
    //        精度内恰等于总量（份额和不会因逐项乘比例而多出/少掉一份）；
    //     ④ **主伤类型 = 取数值最大分量**（判据单源委托 `SoulWeaponRules.MainDamageType`，**禁在本文件另抄一份**；
    //        同值才按 钝→斩→刺→火→冰→毒→雷→灵魂；**不是固定优先序**——壁虱后 钝50+火80 必须判火）。
    //
    // 可复用（规格 §2.13 / T-10，B2 巨魔砸地后续复用）：
    //   `Resolve(asset, totalDamage, fallbackType, includeToolComponents: true)` ⇒ 参与比例的分量额外含
    //   `m_chop` / `m_pickaxe`（砸地 Aoe 资产 50钝/50劈/30镐 三项都留 ⇒ 砍树/挖矿副作用按 P1 已接受保留）；
    //   玩家总量照旧由调用方走 `TrueBodyAttackDamageRules.TrueBodyAttackDamage(...)` 同一公式单源算好传入。
    //   B6 自身（兽模板招武器 `m_damages`）用默认 `includeToolComponents: false`（只按 8 战斗分量分）。
    //
    // 边界口径（与 `TrueBodyAttackDamageRules` 同精神）：
    //   · 资产分量 NaN / ±Infinity / 负数 ⇒ 按 0 计（负分量不参与比例、也不会倒扣别的分量）；
    //   · 总伤害 NaN / ±Infinity / ≤ 0 ⇒ 全 0（不产生负伤害——负伤害在原版会被当回血，比 0 更危险）；
    //   · `fallbackType` 不是 8 个已知口径之一（含 `None`/空串）⇒ 回落分支输出全 0（与 `ToDamageTypes` 旧行为一致）。
    // ============================================================================================

    /// <summary>
    /// 原版 `HitData.DamageTypes` 的 **12 分量** 纯值镜像（字段与顺序逐一对齐，宿主只做逐字段搬运）。
    /// <para>既作 <see cref="TrueBodyDamageSplitRules.Resolve"/> 的资产输入，也作其输出（12 分量）。</para>
    /// </summary>
    public readonly struct TrueBodyDamageVector
    {
        /// <summary>`m_damage`（通用分量；B6 不参与比例，输出恒 0）。</summary>
        public readonly float Damage;
        /// <summary>`m_blunt`（钝）。</summary>
        public readonly float Blunt;
        /// <summary>`m_slash`（斩）。</summary>
        public readonly float Slash;
        /// <summary>`m_pierce`（刺）。</summary>
        public readonly float Pierce;
        /// <summary>`m_chop`（砍树工具分量；B6 不参与比例，B2 复用可含）。</summary>
        public readonly float Chop;
        /// <summary>`m_pickaxe`（挖矿工具分量；B6 不参与比例，B2 复用可含）。</summary>
        public readonly float Pickaxe;
        /// <summary>`m_fire`（火）。</summary>
        public readonly float Fire;
        /// <summary>`m_frost`（冰）。</summary>
        public readonly float Frost;
        /// <summary>`m_lightning`（雷）。</summary>
        public readonly float Lightning;
        /// <summary>`m_poison`（毒）。</summary>
        public readonly float Poison;
        /// <summary>`m_spirit`（灵魂/精神）。</summary>
        public readonly float Spirit;
        /// <summary>`m_nonPlayer`（非玩家伤害源；B6 不参与比例，输出恒 0）。</summary>
        public readonly float NonPlayer;

        public TrueBodyDamageVector(float damage, float blunt, float slash, float pierce, float chop, float pickaxe,
            float fire, float frost, float lightning, float poison, float spirit, float nonPlayer)
        {
            Damage = damage;
            Blunt = blunt;
            Slash = slash;
            Pierce = pierce;
            Chop = chop;
            Pickaxe = pickaxe;
            Fire = fire;
            Frost = frost;
            Lightning = lightning;
            Poison = poison;
            Spirit = spirit;
            NonPlayer = nonPlayer;
        }

        /// <summary>12 分量全 0。</summary>
        public static TrueBodyDamageVector Zero
        {
            get { return new TrueBodyDamageVector(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f); }
        }

        /// <summary>8 个战斗分量之和（钝/斩/刺/火/冰/毒/雷/灵魂；不含通用/工具/非玩家）。</summary>
        public float CombatTotal
        {
            get { return Blunt + Slash + Pierce + Fire + Frost + Poison + Lightning + Spirit; }
        }

        /// <summary>工具分量之和（砍树 + 挖矿）。</summary>
        public float ToolTotal
        {
            get { return Chop + Pickaxe; }
        }

        /// <summary>12 分量总和（给测试做「比例和恰等于总量」核对用；double 累加避免 float 加法顺序漂移）。</summary>
        public double SumAll()
        {
            return (double)Damage + Blunt + Slash + Pierce + Chop + Pickaxe + Fire + Frost + Lightning + Poison + Spirit + NonPlayer;
        }
    }

    /// <summary>分配结论的三类。</summary>
    public enum TrueBodyDamageSplitKind
    {
        /// <summary>我方总量 ≤ 0 / 非有限 ⇒ 全 0（不出伤害）。</summary>
        Zero = 0,

        /// <summary>资产有 &gt; 0 的参与分量 ⇒ 按比例分配总量（B6 主路径）。</summary>
        Proportional = 1,

        /// <summary>资产参与分量全 0 ⇒ 回落单类型（保留今天行为；类型 = 宿主传入的回落类型）。</summary>
        FallbackSingleType = 2,
    }

    /// <summary>一次分配的结论（纯值；宿主只照它写 <c>m_damages</c>，禁自算比例/余数）。</summary>
    public readonly struct TrueBodyDamageSplit
    {
        internal TrueBodyDamageSplit(TrueBodyDamageSplitKind kind, TrueBodyDamageVector damage, string mainType)
        {
            Kind = kind;
            Damage = damage;
            MainType = mainType ?? SoulWeaponRules.None;
        }

        /// <summary>三类结论（见 <see cref="TrueBodyDamageSplitKind"/>）。</summary>
        public TrueBodyDamageSplitKind Kind { get; }

        /// <summary>分配后的 12 分量（B6：只有 8 战斗分量可能有值，其余恒 0）。</summary>
        public TrueBodyDamageVector Damage { get; }

        /// <summary>
        /// 主伤类型（取数值最大分量；回落分支 = 传入的回落类型；零伤 = <see cref="SoulWeaponRules.None"/>）。
        /// </summary>
        public string MainType { get; }
    }

    /// <summary>
    /// 真身多分量分配纯规则（规格 §2.6 K7）。全部纯函数、零状态。
    /// <para>消费点：<c>BeastAttackRuntime.ApplyOurDamage</c>（B6）；后续 <c>B2 巨魔砸地</c> 复用同一入口。</para>
    /// </summary>
    public static class TrueBodyDamageSplitRules
    {
        // 参与分配的分量下标（内部编号；前 8 个为战斗分量，顺序与 SoulWeaponRules.MainDamageType 同）
        private const int IdxBlunt = 0;
        private const int IdxSlash = 1;
        private const int IdxPierce = 2;
        private const int IdxFire = 3;
        private const int IdxFrost = 4;
        private const int IdxPoison = 5;
        private const int IdxLightning = 6;
        private const int IdxSpirit = 7;
        private const int IdxChop = 8;
        private const int IdxPickaxe = 9;

        private const int CombatComponentCount = 8;
        private const int AllComponentCount = 10;

        /// <summary>
        /// 主伤类型 = **取数值最大分量**（单源委托 <see cref="SoulWeaponRules.MainDamageType"/>；同值并列元素优先于物理
        /// （fire→frost→poison→lightning→spirit 先、blunt→slash→pierce 后；Q25）；全 0 ⇒ <see cref="SoulWeaponRules.None"/>）。
        /// <para>工具分量（劈/镐）**不参与**主伤类型判定（沿用 `SoulWeaponRules.MainDamageType` 的 8 口径语义）。</para>
        /// </summary>
        public static string MainDamageType(in TrueBodyDamageVector asset)
        {
            return SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(
                asset.Blunt, asset.Slash, asset.Pierce, asset.Fire, asset.Frost, asset.Poison, asset.Lightning, asset.Spirit));
        }

        /// <summary>
        /// 按资产分量比例把我方总量分配到 12 分量（规格 §2.6）。
        /// - 资产 8 个战斗分量有任意 &gt; 0 ⇒ <see cref="TrueBodyDamageSplitKind.Proportional"/>；
        /// - 全部 ≤ 0 / 非有限 ⇒ <see cref="TrueBodyDamageSplitKind.FallbackSingleType"/>（总量写进
        ///   <paramref name="fallbackType"/> 对应分量；类型未知识别 ⇒ 全 0）；
        /// - 总伤害 ≤ 0 / 非有限 ⇒ <see cref="TrueBodyDamageSplitKind.Zero"/>（全 0）。
        /// <para><paramref name="includeToolComponents"/> 默认 false（B6 口径：只按 8 战斗分量分）；
        /// 传 true 时劈/镐分量一并参与比例（B2 砸地复用，T-10：保留劈/镐分量）。</para>
        /// </summary>
        public static TrueBodyDamageSplit Resolve(in TrueBodyDamageVector asset, float totalDamage, string fallbackType,
            bool includeToolComponents = false)
        {
            double total = Sanitize(totalDamage);
            if (total <= 0d)
            {
                return new TrueBodyDamageSplit(TrueBodyDamageSplitKind.Zero, TrueBodyDamageVector.Zero, SoulWeaponRules.None);
            }

            var values = new double[AllComponentCount];
            values[IdxBlunt] = Sanitize(asset.Blunt);
            values[IdxSlash] = Sanitize(asset.Slash);
            values[IdxPierce] = Sanitize(asset.Pierce);
            values[IdxFire] = Sanitize(asset.Fire);
            values[IdxFrost] = Sanitize(asset.Frost);
            values[IdxPoison] = Sanitize(asset.Poison);
            values[IdxLightning] = Sanitize(asset.Lightning);
            values[IdxSpirit] = Sanitize(asset.Spirit);
            values[IdxChop] = includeToolComponents ? Sanitize(asset.Chop) : 0d;
            values[IdxPickaxe] = includeToolComponents ? Sanitize(asset.Pickaxe) : 0d;

            int participating = includeToolComponents ? AllComponentCount : CombatComponentCount;
            double sum = 0d;
            for (int i = 0; i < participating; i++) sum += values[i];

            if (sum <= 0d)
            {
                // 资产全 0 ⇒ 回落单类型（保留今天的行为）
                if (!SoulWeaponRules.IsKnownDamageType(fallbackType))
                {
                    return new TrueBodyDamageSplit(TrueBodyDamageSplitKind.Zero, TrueBodyDamageVector.Zero, SoulWeaponRules.None);
                }
                float fallbackAmount = (float)total;
                TrueBodyDamageVector single = SingleType(fallbackType, fallbackAmount);
                return new TrueBodyDamageSplit(TrueBodyDamageSplitKind.FallbackSingleType, single, fallbackType);
            }

            // 最大分量：战斗分量部分委托 SoulWeaponRules.MainDamageType 单源（禁第二份判据）；
            // 仅当 includeToolComponents 时再把劈/镐按同一「严格大于才替换」（同值让先者）参与比较。
            string combatMain = MainDamageType(in asset);
            int largest = ComponentIndexOfName(combatMain);
            if (includeToolComponents)
            {
                if (largest < 0)
                {
                    if (values[IdxChop] > 0d) largest = IdxChop;
                    else if (values[IdxPickaxe] > 0d) largest = IdxPickaxe;
                }
                if (largest >= 0)
                {
                    if (values[IdxChop] > values[largest]) largest = IdxChop;
                    if (values[IdxPickaxe] > values[largest]) largest = IdxPickaxe;
                }
            }
            if (largest < 0) largest = FirstPositive(values, participating);

            var alloc = new float[AllComponentCount];
            double assignedOthers = 0d;
            for (int i = 0; i < participating; i++)
            {
                if (i == largest || values[i] <= 0d) continue;
                float share = (float)(total * (values[i] / sum));
                if (float.IsNaN(share) || float.IsInfinity(share) || share < 0f) share = 0f;
                alloc[i] = share;
                assignedOthers += share;
            }
            // 浮点余数归最大分量：最大分量份额 = 总量 − 其余分量已分配之和（份额和不会多/少一份）
            double mainValue = total - assignedOthers;
            alloc[largest] = mainValue > 0d ? (float)mainValue : 0f;

            var result = new TrueBodyDamageVector(
                0f,
                alloc[IdxBlunt], alloc[IdxSlash], alloc[IdxPierce],
                alloc[IdxChop], alloc[IdxPickaxe],
                alloc[IdxFire], alloc[IdxFrost], alloc[IdxLightning], alloc[IdxPoison], alloc[IdxSpirit],
                0f);
            string mainType = ComponentNameOfIndex(largest);
            return new TrueBodyDamageSplit(TrueBodyDamageSplitKind.Proportional, result, mainType);
        }

        /// <summary>
        /// 日志/报告用的一行摘要（例：`proportional[blunt=61.54/frost=38.46]`；
        /// 回落 `fallback[poison=50]`；零伤 `zero`）。只读、确定性、文化无关。
        /// </summary>
        public static string Describe(in TrueBodyDamageSplit split)
        {
            if (split.Kind == TrueBodyDamageSplitKind.Zero) return "zero";
            var sb = new StringBuilder();
            sb.Append(split.Kind == TrueBodyDamageSplitKind.FallbackSingleType ? "fallback[" : "proportional[");
            bool any = false;
            AppendIfPositive(sb, "blunt", split.Damage.Blunt, ref any);
            AppendIfPositive(sb, "slash", split.Damage.Slash, ref any);
            AppendIfPositive(sb, "pierce", split.Damage.Pierce, ref any);
            AppendIfPositive(sb, "fire", split.Damage.Fire, ref any);
            AppendIfPositive(sb, "frost", split.Damage.Frost, ref any);
            AppendIfPositive(sb, "poison", split.Damage.Poison, ref any);
            AppendIfPositive(sb, "lightning", split.Damage.Lightning, ref any);
            AppendIfPositive(sb, "spirit", split.Damage.Spirit, ref any);
            AppendIfPositive(sb, "chop", split.Damage.Chop, ref any);
            AppendIfPositive(sb, "pickaxe", split.Damage.Pickaxe, ref any);
            if (!any) sb.Append("none");
            sb.Append(']');
            return sb.ToString();
        }

        private static void AppendIfPositive(StringBuilder sb, string name, float value, ref bool any)
        {
            if (!(value > 0f)) return;
            if (any) sb.Append('/');
            sb.Append(name);
            sb.Append('=');
            sb.Append(value.ToString("0.##", CultureInfo.InvariantCulture));
            any = true;
        }

        private static double Sanitize(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 0d;
            return value <= 0f ? 0d : value;
        }

        private static int FirstPositive(double[] values, int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (values[i] > 0d) return i;
            }
            return 0;
        }

        private static int ComponentIndexOfName(string type)
        {
            switch (type)
            {
                case SoulWeaponRules.Blunt: return IdxBlunt;
                case SoulWeaponRules.Slash: return IdxSlash;
                case SoulWeaponRules.Pierce: return IdxPierce;
                case SoulWeaponRules.Fire: return IdxFire;
                case SoulWeaponRules.Frost: return IdxFrost;
                case SoulWeaponRules.Poison: return IdxPoison;
                case SoulWeaponRules.Lightning: return IdxLightning;
                case SoulWeaponRules.Spirit: return IdxSpirit;
                default: return -1;
            }
        }

        private static string ComponentNameOfIndex(int index)
        {
            switch (index)
            {
                case IdxBlunt: return SoulWeaponRules.Blunt;
                case IdxSlash: return SoulWeaponRules.Slash;
                case IdxPierce: return SoulWeaponRules.Pierce;
                case IdxFire: return SoulWeaponRules.Fire;
                case IdxFrost: return SoulWeaponRules.Frost;
                case IdxPoison: return SoulWeaponRules.Poison;
                case IdxLightning: return SoulWeaponRules.Lightning;
                case IdxSpirit: return SoulWeaponRules.Spirit;
                case IdxChop: return "chop";
                case IdxPickaxe: return "pickaxe";
                default: return SoulWeaponRules.None;
            }
        }

        private static TrueBodyDamageVector SingleType(string type, float amount)
        {
            switch (type)
            {
                case SoulWeaponRules.Blunt: return new TrueBodyDamageVector(0f, amount, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);
                case SoulWeaponRules.Slash: return new TrueBodyDamageVector(0f, 0f, amount, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);
                case SoulWeaponRules.Pierce: return new TrueBodyDamageVector(0f, 0f, 0f, amount, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);
                case SoulWeaponRules.Fire: return new TrueBodyDamageVector(0f, 0f, 0f, 0f, 0f, 0f, amount, 0f, 0f, 0f, 0f, 0f);
                case SoulWeaponRules.Frost: return new TrueBodyDamageVector(0f, 0f, 0f, 0f, 0f, 0f, 0f, amount, 0f, 0f, 0f, 0f);
                case SoulWeaponRules.Poison: return new TrueBodyDamageVector(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, amount, 0f, 0f);
                case SoulWeaponRules.Lightning: return new TrueBodyDamageVector(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, amount, 0f, 0f, 0f);
                case SoulWeaponRules.Spirit: return new TrueBodyDamageVector(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, amount, 0f);
                default: return TrueBodyDamageVector.Zero;
            }
        }
    }
}
