using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // Boss 真身 · 招式池治理的三张 Core 表（纯 Core 零 UnityEngine / 零 BepInEx / 零 try-catch）
    //
    // 真源（施工单 BA1）：
    //   · `spec-boss-truebody-v1.1.md` §2.2.1（剔除判据）／§2.2.3（产品级剔出轮播清单）／§2.2.5（剥离白名单）
    //   · `decision-supplement-n1n2.md` K-B5（冰球豁免）／K-B10（酸液剥离）／K-B11（S03 投掷剔）／
    //     K-B12（S07 咆哮剔）／K-B13（保留清单定稿）
    //
    // 三张表各自职责单一、**字面量只在这里出现一次**（宿主与测试都只能引用，禁散写）：
    //   ① `BossPoolCarouselExclusions` —— 产品级剔出轮播（K-B13 甲，仅 S07 原生陨石 2 条）；
    //   ② `BossPoolStripWhitelist`    —— 命中生成（③ 真怪 / ⑥ 持久实体）的池路径剥离白名单（K-B10 首批 1 条
//      ＋ B17 投掷补第 2 条）；
    //   ③ `SpawnOnHitPersistentWhitelist` —— ⑥ 命中生成持久实体的豁免白名单（K-B5，冰球 IceBlocker）。
    //
    // ★为什么产品表只有 2 条而不是把「合计剔 13」的 13 条都列进来（读三遍再改）：
    //   「13 条」＝ ② 非攻击 3（S02#1/S04#0/S05#3）＋ ③ 命中生成真怪 3（S03#2/S07#7/S07#11）＋
    //   ④a 刷敌对怪 2（S02#0/S08#6）＋ ④b 动作载体 2（S06#0/S06#3）＋ 本表产品剔出 2（S07#6/S07#9）＋
    //   S07#10 同 anim 去重 1（保普通版，BA2 已落地：Core 单源 `BossPoolAnimDedupeRules`）。前 9 条**已经由机制判据在
    //   `BeastAttackPoolFilterRules.Classify` 里剔掉**，规格 §2.2.3 明写「无需另列」。
    //   若把它们再抄进本表，则「去 ④a 判据 ⇒ 召根回池」的变异会被本表继续挡住（变异锁失牙）⇒
    //   这正是产品表必须与机制判据分层、不重复登记的原因。
    // ============================================================================================

    /// <summary>一条「产品级剔出轮播」：某只 Boss 的某件武器不进左键轮播（键＝魂号＋武器名，Ordinal）。</summary>
    public struct BossPoolCarouselExclusion
    {
        /// <summary>魂号（`S01`…`S08`）。</summary>
        public readonly string Soul;

        /// <summary>武器 prefab / ItemDrop 的 GameObject 名（与 `MonsterAttackTemplate.SourceName` 同源）。</summary>
        public readonly string WeaponName;

        /// <summary>为什么剔（决策编号 + 一句人话，只用于台账/日志归因）。</summary>
        public readonly string Reason;

        public BossPoolCarouselExclusion(string soul, string weaponName, string reason)
        {
            Soul = soul;
            WeaponName = weaponName;
            Reason = reason;
        }
    }

    /// <summary>
    /// Boss 池产品级剔出轮播表（K-B13 甲；规格 §2.2.3）。**只有 2 条**（读类注释「为什么产品表只有 2 条」）。
    /// <para>与机制判据分层：判据管「会刷敌对怪/会召怪/会生成持久实体」这类**机制不干净**；
    /// 本表管「机制干净但产品上不想进轮播」——S07 槽1 陨石雨机制位（含每波 2 只友方灰烬）保留后，
    /// 原生池里的两条陨石若再进轮播就是同一只 Boss 两套陨石。</para>
    /// </summary>
    public static class BossPoolCarouselExclusions
    {
        private static readonly BossPoolCarouselExclusion[] s_entries =
        {
            new BossPoolCarouselExclusion("S07", "Fader_Meteors", "K-B13甲 防与槽1 陨石雨机制位重复（含友方灰烬）"),
            new BossPoolCarouselExclusion("S07", "Fader_Meteors_Intense", "K-B13甲 同上（Intense 变体）"),
        };

        /// <summary>表本体（只读视图；快照测试逐条核对）。</summary>
        public static IReadOnlyList<BossPoolCarouselExclusion> Entries { get { return s_entries; } }

        /// <summary>表条数（快照锁用）。</summary>
        public static int Count { get { return s_entries.Length; } }

        /// <summary>
        /// 这条武器是否被产品级剔出轮播（魂号＋武器名 Ordinal 相等；武器名容忍 Unity 克隆后缀 `(Clone)`）。
        /// 兽池（`B01`…）不会命中本表任何一条 ⇒ 反向守卫：兽池 55 零变化。
        /// </summary>
        public static bool IsExcluded(string soulId, string weaponName)
        {
            if (string.IsNullOrEmpty(soulId) || string.IsNullOrEmpty(weaponName)) return false;
            string clean = NormalizePrefabName(weaponName);
            for (int i = 0; i < s_entries.Length; i++)
            {
                if (string.Equals(s_entries[i].Soul, soulId, StringComparison.Ordinal)
                    && string.Equals(s_entries[i].WeaponName, clean, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>命中的剔出原因（没命中返回 null）。日志归因用。</summary>
        public static string ReasonFor(string soulId, string weaponName)
        {
            if (string.IsNullOrEmpty(soulId) || string.IsNullOrEmpty(weaponName)) return null;
            string clean = NormalizePrefabName(weaponName);
            for (int i = 0; i < s_entries.Length; i++)
            {
                if (string.Equals(s_entries[i].Soul, soulId, StringComparison.Ordinal)
                    && string.Equals(s_entries[i].WeaponName, clean, StringComparison.Ordinal))
                    return s_entries[i].Reason;
            }
            return null;
        }

        /// <summary>去掉 Unity 克隆后缀 `(Clone)` 并 trim（prefab 名比对口径单源）。</summary>
        public static string NormalizePrefabName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string n = raw.Trim();
            const string cloneSuffix = "(Clone)";
            if (n.EndsWith(cloneSuffix, StringComparison.Ordinal))
                n = n.Substring(0, n.Length - cloneSuffix.Length).Trim();
            return n;
        }
    }

    /// <summary>
    /// 池路径剥离白名单（`m_spawnOnHit`）：名单内弹体在池路径被剥（实际剥离 Prefix 接线归 BA4
    /// `BossPoolStripRules.ShouldStripOnHit` 三门控 owner∧真身∧本名单），池判据据此**豁免留池**——
    /// ③（命中生成真怪，K-B10）与 ⑥（命中生成持久实体，B17 投掷补）两处共用这一份名单。
    /// 键＝**弹体 prefab 名**（`Attack.m_attackProjectile` 的名字，去 `(Clone)`）。
    /// <para>成员（2 条）：① `SeekerQueen_projectile_spit`（S06#4 酸液弹幕：每发 30% 召 SeekerBrood）；
    /// ② `trollsnow_throw_projectile`（B17 冰霜巨魔投掷 `trollsnow_throw`：命中生成持久雪松原木
    /// `PineTree_Snow_log_half_frost_troll`（`ZNetView.m_persistent=1`）会被 ⑥ 剔，剥掉生成后保留投掷招）。</para>
    /// <para>兽池 B20#1 产卵的弹体是 `gjall_egg_projectile`（不在名单）⇒ 仍按 ③ 剔。</para>
    /// </summary>
    public static class BossPoolStripWhitelist
    {
        private static readonly string[] s_names =
        {
            "SeekerQueen_projectile_spit",
            "trollsnow_throw_projectile",
        };

        /// <summary>白名单本体（只读视图；快照锁逐条核对）。</summary>
        public static IReadOnlyList<string> Names { get { return s_names; } }

        /// <summary>白名单条数（快照锁用）。</summary>
        public static int Count { get { return s_names.Length; } }

        /// <summary>弹体 prefab 名是否在剥离白名单内（容忍 `(Clone)` 后缀）。</summary>
        public static bool Contains(string projectilePrefabName)
        {
            if (string.IsNullOrEmpty(projectilePrefabName)) return false;
            string clean = BossPoolCarouselExclusions.NormalizePrefabName(projectilePrefabName);
            for (int i = 0; i < s_names.Length; i++)
            {
                if (string.Equals(s_names[i], clean, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// ⑥「命中生成持久实体」的**豁免白名单**（K-B5；规格 §2.2.1）。
    /// ⑥ 判「三处 spawnOnHit 的**直接生成物**带 `ZNetView.persistent=true`」；名单内的生成物豁免、
    /// 留池保留。首批仅 `IceBlocker`（S04#4 冰球 16 发命中留下的冰障：`Destructible` HP10 ＋ `ttl30` 自毁 ＋
    /// `ZNetView.persistent=1`——**不是永久残留**，尘拍板原样保留）。
    /// <para>交叉事实（防以后收窄 ① 时踩雷）：兽池 B16#1 `seeker_land` 也命中 ⑥（与冰龙共用
    /// `dragon_ice_projectile`→`IceBlocker`），但它已被 ① 飞行开关先剔、不在 55 条池内；且本豁免名单同样
    /// 覆盖它 ⇒ 即便 ① 将来收窄也不会被 ⑥ 误剔。</para>
    /// </summary>
    public static class SpawnOnHitPersistentWhitelist
    {
        private static readonly string[] s_names =
        {
            "IceBlocker",
        };

        /// <summary>白名单本体（只读视图；快照锁逐条核对）。</summary>
        public static IReadOnlyList<string> Names { get { return s_names; } }

        /// <summary>白名单条数（快照锁用）。</summary>
        public static int Count { get { return s_names.Length; } }

        /// <summary>直接生成物 prefab 名是否在 ⑥ 豁免白名单内（容忍 `(Clone)` 后缀）。</summary>
        public static bool Contains(string spawnPrefabName)
        {
            if (string.IsNullOrEmpty(spawnPrefabName)) return false;
            string clean = BossPoolCarouselExclusions.NormalizePrefabName(spawnPrefabName);
            for (int i = 0; i < s_names.Length; i++)
            {
                if (string.Equals(s_names[i], clean, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }
}
