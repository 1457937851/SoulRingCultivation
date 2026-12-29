using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 兽武魂真身重做 B2 · 巨魔砸地「接」＋ Boss 真身重做 BA3 · 二级载体伤害接管规则
    // （**唯一真源**，纯 Core 零 UnityEngine / 零 BepInEx / 零 try-catch）
    //
    // 规格真源：
    //   · 兽波 B2：`.scratch/mp-a13-keys/spec-truebody-rework-v2.md` §2.13（口径卡 P1/K13、T-10）
    //   · Boss 波 BA3：`.scratch/mp-boss-truebody/spec-boss-truebody-v1.1.md` §2.2.4（M-B2 计数 /
    //     M-B4 匹配语义 / T-B04 工具分量 / T-B09 技术裁定）；决策 K-B13/Q4/Q9；取证
    //     `forensics-boss-clean-audit.tsv`。
    //
    // 口径（K-B13 + Q4 甲/Q9 甲）：
    //   · 二级载体（弹体本身是生成器/「弹体直接是 Aoe」）的**固定伤害**不吃玩家属性 ⇒ 接管的做法是
    //     把这一份固定伤害的**底数换成按玩家属性算的总量**，比例仍按载体资产 12 分量原样搬运。
    //     形状/半径/ttl/命中间隔/目标过滤/联机链全部原样保留（不改原版资产）。
    //   · 总量单源：宿主调 `TrueBodyAttackDamageRules.TrueBodyAttackDamage(...)`（与 ApplyOurDamage
    //     同一爪伤公式；真身 +60% 由下游乘区负责 ⇒ 传 `BeastAttackRuntime.TrueBodyBonusPctHandledDownstream`＝0）。
    //   · 分配复用 B6 `TrueBodyDamageSplitRules`（禁第二份比例/余数/回落判据）。
    //
    // ★M-B2 计数口径（三处统一，禁混）：
    //   · 去重后**池内接管 6 条招 / 6 个 Boss 载体 prefab**：
    //       S05#1 陨石 `projectile_meteor` ／ S05#2 新星 `aoe_nova` ／ S07#0 裂隙 `Fader_Fissure_AOE`
    //       ／ S07#8 火墙 `Fader_WallOfFire_AOE` ／ S07#5 吐息 `Fader_Flamebreath_AOE`
    //       ／ S08#5 冰刺雨 `projectile_spikes_frozenking`。
    //   · Core 名单表 `TakeoverCarrierNames`＝**8 个名字**（6 Boss 载体 ＋ B2 砸地 `troll_groundslam_aoe`
    //     ＋ B17 冰霜巨魔砸地 `trollsnow_groundslam_aoe`（B17 缺口补：forensics-trollfrost-pool.md §1.3））。
    //   · K-B13「7 条」＝去重前攻击条目计数（S07#0/#10 共用 Fader_Fissure_AOE；#10 去重剔后池内仅 #0）。
    //   · S07#6/#9 的原生陨石（`projectile_meteor_fader`）按 K-B13 甲剔出轮播 ⇒ **不在名单**。
    //
    // ★M-B4/T-B09 认实例匹配语义（精确 prefab 名，禁含子串）：
    //   · 去 Unity `Instantiate` 的 `(Clone)` 后缀后 **Ordinal 相等**才算命中；
    //   · 禁沿用含子串语义（`IndexOf>=0`）—— 否则 `projectile_meteor` 会误认 `projectile_meteor_fader`。
    //
    // ★T-B09 固定伤害判别（免误伤工坊自定义弹）：
    //   · Projectile 载体：仅 `hitData == null` 才改写（SpawnAbility 二次生成传 null＝固定伤害；
    //     武器/工坊注入传非 null＝已吃玩家伤害 ⇒ 跳过，保护工坊陨石弹 catalog:164）；
    //   · Aoe 载体：仅 `hitData == null || !useAttackSettings` 才改写。
    //     **★Flamebreath 关键 nuance**：它弹体直接是 Aoe，FireProjectileBurst 传**非 null** 武器 hitData，
    //     但 `m_useAttackSettings=0` ⇒ Aoe.Setup 忽略 hitData 吃 prefab 固定值 ⇒ 仍须接管；
    //     若只用「hitData==null」会漏掉它，故必须叠 `!useAttackSettings`。
    //     `hitData != null ∧ useAttackSettings == 1` ⇒ 已吃武器伤害 ⇒ 跳过（bonemass_aoe 本就按名排除）。
    //   · B2 砸地 `troll_groundslam_aoe`：Attack.cs:1487 传 null ⇒ hitData==null 成立，判别兼容。
    //
    // ★T-B04 工具分量：Boss 载体 `includeToolComponents: false`（与 ApplyOurDamage 主武器一致，
    //   劈/镐不参与比例）；砸地类载体（B2 `troll_groundslam_aoe` ＋ B17 `trollsnow_groundslam_aoe`）
    //   `true`（T-10：砍树/挖矿副作用 P1 已知情接受；B17 砸地资产 钝220+劈100+镐100 与 B2 同结构）。
    //
    // ★守卫三条件结构不变（生死线）：`owner==本地玩家 ∧ TrueBodyInput.IsActive ∧ 认实例`。
    //   （`ShouldRewrite*` 的两个判别参数只在第三条件之后叠加，不替代任一守卫。）
    //
    // 联机副作用（写交付/CHANGELOG）：保留原版链 ⇒ 树/石/建筑（含队友基地）照打不分归属；附近敌对怪也打；
    // 队友玩家本人与驯养动物不打（原版阵营过滤）；只在出手者端跑一次（不双结算）。双端未实测（B 级源码读证）。
    // ============================================================================================

    /// <summary>
    /// Boss 真身二级载体伤害接管（含 B2 巨魔砸地）的纯规则：名单表 ＋ 精确匹配 ＋ 守卫 ＋ 固定伤害判别 ＋
    /// 复用 B6 多分量分配入口。
    /// <para>消费点：<c>src/BeastGroundslamAoePatch.cs</c>（Aoe.Setup Postfix ＋ Projectile.Setup Postfix 的
    /// `ShouldRewrite*`）、<c>src/BossTrueBodyPureAoePatch.cs</c>（修②：纯 Aoe 载体补 `Aoe.Setup` 前的窄门
    /// `ShouldInjectAoeSetup` ＋ 名单前置筛 `MatchesTakeoverCarrier`）。</para>
    /// </summary>
    public static class BeastGroundslamAoeRules
    {
        /// <summary>
        /// B2 砸地命中生成物 prefab 名（UnityPy 第一手资产：武器 `troll_groundslam` 的
        /// `SharedData.m_spawnOnHit` → GameObject `troll_groundslam_aoe`，PathID `6367659113539967960`）。
        /// </summary>
        public const string AoePrefabName = "troll_groundslam_aoe";

        /// <summary>
        /// B17 冰霜巨魔砸地命中生成物 prefab 名（B17 缺口补：UnityPy 第一手资产，见
        /// `.scratch/mp-boss-truebody/forensics-trollfrost-pool.md` §1.3 —— 武器 `trollsnow_groundslam` /
        /// `trollsnow_groundslam_r`（左右脚）的 `SharedData.m_spawnOnHit` → GameObject
        /// `trollsnow_groundslam_aoe`；`Aoe.m_radius=10`、`m_damage` 钝220+劈100+镐100、
        /// `m_useAttackSettings=0`、`ZNetView.m_persistent=0`、ttl 4）。
        /// </summary>
        public const string TrollFrostAoePrefabName = "trollsnow_groundslam_aoe";

        /// <summary>Unity <c>Object.Instantiate(prefab)</c> 给克隆体追加的名字后缀。</summary>
        private const string CloneSuffix = "(Clone)";

        /// <summary>
        /// 接管名单表（**M-B2＋B17 补：8 个名字 ＝ 6 个 Boss 载体 ＋ B2 砸地 `troll_groundslam_aoe`
        /// ＋ B17 砸地 `trollsnow_groundslam_aoe`**）。
        /// <para>第一手资产来源：`.scratch/mp-boss-truebody/forensics-boss-clean-audit.tsv`（Boss 7 条）＋
        /// `forensics-trollfrost-pool.md` §1.3（B17 砸地生成物）。
        /// 名单成员按 `(Clone)` 去除后 Ordinal 全等匹配（见 <see cref="MatchesTakeoverCarrier"/>）。</para>
        /// </summary>
        public static readonly string[] TakeoverCarrierNames =
        {
            AoePrefabName,                    // B2 砸地 troll_groundslam_aoe（includeToolComponents=true 保留 T-10）
            "aoe_nova",                       // S05#2 GoblinKing_Nova（Attack.m_spawnOnTrigger，useAttackSettings=0）
            "projectile_meteor",              // S05#1 GoblinKing_Meteors（SpawnAbility → Projectile）
            "Fader_Fissure_AOE",              // S07#0 Fader_Fissure（SpawnAbility → Aoe，useAttackSettings=0）
            "Fader_WallOfFire_AOE",           // S07#8 Fader_WallOfFire（SpawnAbility → Aoe，useAttackSettings=0）
            "Fader_Flamebreath_AOE",          // S07#5 Fader_Flamebreath（弹体直接是 Aoe，hitData≠null 但 useAttackSettings=0）
            "projectile_spikes_frozenking",   // S08#5 FrozenKing_SpikeRain（SpawnAbility → Projectile）
            TrollFrostAoePrefabName,          // B17 砸地 trollsnow_groundslam_aoe（左右脚同名；includeToolComponents=true 同 B08 砸地）
        };

        /// <summary>
        /// 去 Unity 克隆后缀 `(Clone)`（仅尾部、Ordinal）；空/null ⇒ 空串。其余原样返回（不做大小写/空白处理）。
        /// </summary>
        public static string StripCloneSuffix(string gameObjectName)
        {
            if (string.IsNullOrEmpty(gameObjectName)) return "";
            if (gameObjectName.Length > CloneSuffix.Length
                && gameObjectName.EndsWith(CloneSuffix, StringComparison.Ordinal))
            {
                return gameObjectName.Substring(0, gameObjectName.Length - CloneSuffix.Length);
            }
            return gameObjectName;
        }

        /// <summary>
        /// 认实例判据（接管名单）：去 `(Clone)` 后与 <see cref="TakeoverCarrierNames"/> 中某个名字 **Ordinal 相等**。
        /// <para>★禁含子串：`projectile_meteor` 不得命中 `projectile_meteor_fader`（T-B09）。</para>
        /// </summary>
        public static bool MatchesTakeoverCarrier(string gameObjectName)
        {
            string name = StripCloneSuffix(gameObjectName);
            if (name.Length == 0) return false;
            for (int i = 0; i < TakeoverCarrierNames.Length; i++)
            {
                if (string.Equals(TakeoverCarrierNames[i], name, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// B2 砸地专属认实例判据：去 `(Clone)` 后与 <see cref="AoePrefabName"/> **Ordinal 相等**
        /// （T-B09 精确匹配；旧含子串语义作废）。
        /// <para>用途：① B2 工具分量口径（<see cref="UsesToolComponents"/>）；
        /// ② 旧锁回归锚。`troll_groundslam`（武器名，少 `_aoe`）不命中。</para>
        /// </summary>
        public static bool MatchesGroundslamAoe(string gameObjectName)
        {
            return string.Equals(StripCloneSuffix(gameObjectName), AoePrefabName, StringComparison.Ordinal);
        }

        /// <summary>
        /// B17 冰霜巨魔砸地认实例判据（B17 缺口补）：去 `(Clone)` 后与 <see cref="TrollFrostAoePrefabName"/>
        /// **Ordinal 相等**（T-B09 精确匹配，禁含子串）。
        /// <para>用途：砸地类工具分量口径（<see cref="UsesToolComponents"/>）。武器名 `trollsnow_groundslam` /
        /// `trollsnow_groundslam_r`（少 `_aoe`）不命中；B2 的 `troll_groundslam_aoe` 也不命中本判据。</para>
        /// </summary>
        public static bool MatchesTrollFrostGroundslamAoe(string gameObjectName)
        {
            return string.Equals(StripCloneSuffix(gameObjectName), TrollFrostAoePrefabName, StringComparison.Ordinal);
        }

        /// <summary>
        /// 门条件（三条件同时成立才改写；守卫结构一字不动，只名单成员变）：
        /// ① <paramref name="ownerIsLocalPlayer"/>：`owner == Player.m_localPlayer`（原版怪物自己放 ⇒ 出手者是怪物 ⇒ 不进）；
        /// ② <paramref name="trueBodyActive"/>：`TrueBodyInput.IsActive`（非真身期不碰）；
        /// ③ <see cref="MatchesTakeoverCarrier"/>：认实例（8 名字名单，精确匹配）。
        /// </summary>
        public static bool ShouldRewrite(bool ownerIsLocalPlayer, bool trueBodyActive, string gameObjectName)
        {
            return ownerIsLocalPlayer && trueBodyActive && MatchesTakeoverCarrier(gameObjectName);
        }

        /// <summary>
        /// Projectile.Setup 侧判别（T-B09）：守卫三条件 ＋ **仅 `hitData == null` 才改写**
        /// （SpawnAbility 二次生成传 null＝固定伤害需接管；武器/工坊注入传非 null＝已吃玩家伤害 ⇒ 跳过）。
        /// </summary>
        public static bool ShouldRewriteProjectile(bool ownerIsLocalPlayer, bool trueBodyActive, string gameObjectName,
            bool hitDataIsNull)
        {
            return ShouldRewrite(ownerIsLocalPlayer, trueBodyActive, gameObjectName) && hitDataIsNull;
        }

        /// <summary>
        /// Aoe.Setup 侧判别（T-B09）：守卫三条件 ＋ **仅 `hitData == null || !useAttackSettings` 才改写**。
        /// <para>★Flamebreath：hitData≠null 但 useAttackSettings=false ⇒ 仍接管（Aoe.Setup 忽略 hitData 吃 prefab 固定值）；
        /// hitData≠null ∧ useAttackSettings=true ⇒ 已吃武器 ⇒ 跳过（保护工坊/武魂注入弹）。</para>
        /// </summary>
        public static bool ShouldRewriteAoe(bool ownerIsLocalPlayer, bool trueBodyActive, string gameObjectName,
            bool hitDataIsNull, bool useAttackSettings)
        {
            return ShouldRewrite(ownerIsLocalPlayer, trueBodyActive, gameObjectName) && (hitDataIsNull || !useAttackSettings);
        }

        /// <summary>
        /// 「`SpawnAbility` 生成纯 Aoe 载体后补一次 `Aoe.Setup`」窄门（BA10 r6 裁决 §2 · 修②）。
        /// <para>根因（反编译 `SpawnAbility.Spawn` 结构事实）：纯 Aoe 载体（无 Projectile／无 Character，如
        /// S07 `Fader_Fissure_AOE`／`Fader_WallOfFire_AOE`）走 `SpawnAbility` 生成时，原版从不调 `Aoe.Setup`
        /// ⇒ 本类 `ShouldRewriteAoe` 所在的 `Aoe.Setup` Postfix 永不触发 ⇒ 载体吃原版固定伤害。
        /// 修法＝对这批载体补调一次 `Aoe.Setup`，让既有 Postfix 接管；本判据决定「补不补」。</para>
        /// <para>★守卫三条件与 <see cref="ShouldRewrite"/> 同一判据单源（禁另写第二份）：
        /// ① <paramref name="ownerIsLocalPlayer"/>：生成器 owner 是本地玩家（原版怪物自放 ⇒ 假 ⇒ 不补，一字不动）；
        /// ② <paramref name="trueBodyActive"/>：真身激活（非真身期不补）；
        /// ③ <see cref="MatchesTakeoverCarrier"/>：载体名 ∈ 接管名单（8 名字精确匹配，禁含子串）。</para>
        /// </summary>
        public static bool ShouldInjectAoeSetup(bool ownerIsLocalPlayer, bool trueBodyActive, string gameObjectName)
        {
            return ShouldRewrite(ownerIsLocalPlayer, trueBodyActive, gameObjectName);
        }

        /// <summary>
        /// T-B04：该载体是否把工具分量（劈/镐）纳入比例。**砸地类载体为 true**：B2 砸地 `troll_groundslam_aoe`
        /// （T-10 保留）与 B17 砸地 `trollsnow_groundslam_aoe`（B17 缺口补，同机制同口径；资产 钝220+劈100+镐100）；
        /// 6 个 Boss 载体一律 false（与 ApplyOurDamage 主武器一致）。
        /// </summary>
        public static bool UsesToolComponents(string gameObjectName)
        {
            return MatchesGroundslamAoe(gameObjectName) || MatchesTrollFrostGroundslamAoe(gameObjectName);
        }

        /// <summary>回落类型单源：`ResolveDamageType(主伤类型, soulId)`（与 B6 同口径）。</summary>
        private static string ResolveFallbackType(in TrueBodyDamageVector asset, string soulId)
        {
            string mainType = TrueBodyDamageSplitRules.MainDamageType(in asset);
            return TrueBodyAttackDamageRules.ResolveDamageType(mainType, soulId);
        }

        /// <summary>
        /// B2 砸地换算入口（旧签名保留）：复用 B6 <see cref="TrueBodyDamageSplitRules"/>（**禁第二份比例/余数/回落判据**）：
        /// 资产 12 分量按比例（**含劈/镐工具分量**，T-10）分配 <paramref name="totalDamage"/>；
        /// 全 0 资产回落该魂爪击类型（`ResolveDamageType(主伤类型, soulId)` 单源，与 B6 同口径）。
        /// </summary>
        public static TrueBodyDamageSplit Resolve(in TrueBodyDamageVector asset, float totalDamage, string soulId)
        {
            string fallbackType = ResolveFallbackType(in asset, soulId);
            return TrueBodyDamageSplitRules.Resolve(in asset, totalDamage, fallbackType, includeToolComponents: true);
        }

        /// <summary>
        /// 按载体名换算入口（BA3 宿主消费）：工具分量口径由 <see cref="UsesToolComponents"/> 单源决定
        /// （B2 砸地 true／6 个 Boss 载体 false，T-B04）；其余与 <see cref="Resolve(in TrueBodyDamageVector, float, string)"/> 同源。
        /// </summary>
        public static TrueBodyDamageSplit ResolveForCarrier(in TrueBodyDamageVector asset, float totalDamage,
            string soulId, string gameObjectName)
        {
            string fallbackType = ResolveFallbackType(in asset, soulId);
            return TrueBodyDamageSplitRules.Resolve(in asset, totalDamage, fallbackType,
                includeToolComponents: UsesToolComponents(gameObjectName));
        }
    }
}
