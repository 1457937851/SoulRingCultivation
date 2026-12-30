using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    public class DdMonsterInfo : MonoBehaviour
    {
        public int Year;
        public bool Elite;
        // 出生生态表键（MonsterYear.BiomeKey 单源，EnsureInfo 按怪物坐标取一次后缓存）：
        // 群系精英倍率（MonsterScalingRules.EliteScaleForBiome）消费点只读本字段，不在受击/血量热路径重算 FindBiome。
        // 非持久字段（不进 ZDO、不新增 ZDO 键/RPC）；召唤体/调试靶怪走 Year=0 墓碑链，不读本字段。
        public string BiomeKey = null;
        public bool Init;
        public bool Scaled;
        public string AffixCsv = "";
        // 缓存（避免 GetMaxHealth / 命中时反复解析词缀字符串）
        public float HpMult = 1f;
        public float DmgMult = 1f;
        // M1-b（B4）：年份质量倍率（真单位召唤体的最大生命/出伤；普通怪恒 1f = 零变化）。
        // 与 Year/HpMult 相互独立：召唤体走年份墓碑（Year=0/Init=true）但保留自己的质量通道；
        // RefreshCache 刻意不重置本字段（它只按 Year/AffixCsv 重算 Hp/Dmg，质量写入点在 SummonUnitRuntime.Spawn）。
        public float QualityMult = 1f;
        public string AffixText = "";
        public string CachedAffix = null;
        // 原版头顶血条（EnemyHud）用的富文本后缀：年份 + 词缀
        public string HudText = "";

        public void RefreshCache()
        {
            HpMult = MonsterYear.HpMult(Year) * Affix.HpMultiplier(AffixCsv);
            DmgMult = MonsterYear.DmgMult(Year) * Affix.DmgMultiplier(AffixCsv);
            AffixText = Affix.Display(AffixCsv);
            CachedAffix = AffixCsv;
            RefreshHudText();
        }

        public void RefreshHudText()
        {
            HudText = MonsterYear.BuildHudPrefix(Year, Elite, AffixText);
        }
    }

    // 怪物年份/词缀并入原版头顶血条（EnemyHud）：
    // EnemyHud.ShowHud / UpdateHuds 每次都用 Character.GetHoverName() 刷新名字文本，
    // 所以直接改写返回值即可，不再自绘一层会漂的屏幕空间标签。
    // 显示顺序按用户要求：年份 词缀 名字（例如「258年 雷电 鬓猪」），不加「词缀」二字
    [HarmonyPatch(typeof(Character), "GetHoverName")]
    public static class PatchGetHoverName
    {
        static void Postfix(Character __instance, ref string __result)
        {
            try
            {
                if (__instance == null || __instance is Player) return;
                if (!DouluoPlugin.CfgRingLabels.Value) return;
                var info = __instance.GetComponent<DdMonsterInfo>();
                if (info == null || info.Year <= 0) return;
                string prefix = info.HudText;
                if (string.IsNullOrEmpty(prefix)) prefix = MonsterYear.BuildHudPrefix(info.Year, info.Elite, info.AffixText);
                if (prefix.Length == 0) return;
                // 两行居中：第一行「年份 词缀」，第二行怪物名字（名字短，一眼能读到）
                __result = prefix + "\n" + (__result ?? "");
            }
            catch { }
        }
    }

    // 原版头顶血条放大：词条变长后，血条按比例加宽、整体略微放大，视觉上匹配文字
    [HarmonyPatch(typeof(EnemyHud), "UpdateHuds")]
    public static class PatchEnemyHudStyle
    {
        private const System.Reflection.BindingFlags BF = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;

        private class Base
        {
            public Vector3 PlateScale = Vector3.one;
            public Vector3 HealthScale = Vector3.one;
            public Vector2 NamePos;
            public Vector2 HealthPos;
            public Vector2 AlertedPos;
            public Vector2 AwarePos;
        }

        private static readonly System.Collections.Generic.Dictionary<int, Base> s_base = new System.Collections.Generic.Dictionary<int, Base>();
        private static System.Reflection.FieldInfo s_huds;
        private static System.Reflection.FieldInfo s_gui;

        static void Postfix()
        {
            try
            {
                var hud = EnemyHud.instance;
                if (hud == null) return;
                if (s_huds == null) s_huds = typeof(EnemyHud).GetField("m_huds", BF);
                var dict = s_huds != null ? s_huds.GetValue(hud) as System.Collections.IDictionary : null;
                if (dict == null) return;

                float plateScale = DouluoPlugin.CfgHudScale != null ? DouluoPlugin.CfgHudScale.Value : 1f;
                float barMul = DouluoPlugin.CfgHudBarWidth != null ? DouluoPlugin.CfgHudBarWidth.Value : 1f;
                bool enabled = DouluoPlugin.CfgRingLabels == null || DouluoPlugin.CfgRingLabels.Value;

                foreach (System.Collections.DictionaryEntry kv in dict)
                {
                    var c = kv.Key as Character;
                    var hd = kv.Value;
                    if (c == null || hd == null) continue;
                    var info = c.GetComponent<DdMonsterInfo>();
                    bool ours = enabled && info != null && info.Year > 0;
                    Apply(hd, ours, plateScale, barMul);
                }
            }
            catch { }
        }

        private static void Apply(object hd, bool ours, float plateScale, float barMul)
        {
            if (s_gui == null) s_gui = hd.GetType().GetField("m_gui", BF);
            var gui = s_gui != null ? s_gui.GetValue(hd) as GameObject : null;
            if (gui == null) return;
            var plate = gui.transform;

            Base b;
            if (!s_base.TryGetValue(gui.GetInstanceID(), out b))
            {
                b = new Base();
                b.PlateScale = plate.localScale;
                var health0 = plate.Find("Health");
                if (health0 != null) b.HealthScale = health0.localScale;
                b.NamePos = PosOf(plate, "Name");
                b.HealthPos = PosOf(plate, "Health");
                b.AlertedPos = PosOf(plate, "Alerted");
                b.AwarePos = PosOf(plate, "Aware");
                s_base[gui.GetInstanceID()] = b;
            }

            float ps = ours ? Mathf.Max(1f, plateScale) : 1f;
            Vector3 wantPlate = new Vector3(b.PlateScale.x * ps, b.PlateScale.y * ps, b.PlateScale.z * ps);
            if ((plate.localScale - wantPlate).sqrMagnitude > 1e-6f) plate.localScale = wantPlate;

            var health = plate.Find("Health");
            if (health != null)
            {
                float bx = ours ? Mathf.Max(1f, barMul) : 1f;
                Vector3 wantBar = new Vector3(b.HealthScale.x * bx, b.HealthScale.y, b.HealthScale.z);
                if ((health.localScale - wantBar).sqrMagnitude > 1e-6f) health.localScale = wantBar;
            }

            // 调试用：强制显示（不看相机视野）
            if (ours && DouluoPlugin.CfgHudForceShow != null && DouluoPlugin.CfgHudForceShow.Value && !gui.activeSelf)
                gui.SetActive(true);

            // 名字改成两行后整体上移：名字避开血条，警戒/注意图标再多抬一些避开第一行
            float lift = ours ? (DouluoPlugin.CfgHudNameLift != null ? DouluoPlugin.CfgHudNameLift.Value : 0f) : 0f;
            float iconLift = ours ? (DouluoPlugin.CfgHudIconLift != null ? DouluoPlugin.CfgHudIconLift.Value : lift) : 0f;
            SetPos(plate, "Name", b.NamePos, lift);
            SetPos(plate, "Alerted", b.AlertedPos, iconLift);
            SetPos(plate, "Aware", b.AwarePos, iconLift);
        }

        private static Vector2 PosOf(Transform plate, string path)
        {
            var t = plate.Find(path) as RectTransform;
            return t != null ? t.anchoredPosition : Vector2.zero;
        }

        private static void SetPos(Transform plate, string path, Vector2 basePos, float lift)
        {
            var t = plate.Find(path) as RectTransform;
            if (t == null) return;
            var want = new Vector2(basePos.x, basePos.y + lift);
            if ((t.anchoredPosition - want).sqrMagnitude > 1e-4f) t.anchoredPosition = want;
        }
    }

    // 怪物 Awake 时 ZDO/年份可能还没就绪（典型：联机客机）：延迟重试初始化年份
    public class DdMonsterInit : MonoBehaviour
    {
        // 已重试的真实秒数（Time.deltaTime 累计，不是帧数）：保证 10 秒窗口真的是 10 秒
        public float Tries;

        void Update()
        {
            var info = GetComponent<DdMonsterInfo>();
            // 已经成功拿到年份 => 直接退场
            if (!MonsterInitRules.ShouldKeepRetrying(Tries, info != null && info.Init))
            {
                Destroy(this);
                return;
            }
            Tries += Time.deltaTime;
            if (!MonsterInitRules.ShouldKeepRetrying(Tries, false))
            {
                Destroy(this);
                return;
            }
            var c = GetComponent<Character>();
            if (c == null)
            {
                Destroy(this);
                return;
            }
            var got = MonsterYear.EnsureInfo(c);
            // 延迟赋年成功：必须和 Awake 路径一样把当前血量同步到新上限，
            // 否则会出现「血上限涨了、当前血还是旧的」残血怪
            if (got != null && MonsterInitRules.ShouldSyncHealthOnInit(got.Year))
            {
                c.SetHealth(c.GetMaxHealth());
            }
        }
    }

    public static class MonsterYear
    {
        // 枚举 ↔ Core 生态表键九对（坑：枚举 Heightmap.Biome.AshLands ≠ 表键 "Ashlands"）：
        // 一张表同时供「出生生态取键」与「锚点老家键反查枚举」用，避免同语义两处各写一份。
        private static readonly KeyValuePair<Heightmap.Biome, string>[] s_biomeKeys =
        {
            new KeyValuePair<Heightmap.Biome, string>(Heightmap.Biome.Meadows, "Meadows"),
            new KeyValuePair<Heightmap.Biome, string>(Heightmap.Biome.BlackForest, "BlackForest"),
            new KeyValuePair<Heightmap.Biome, string>(Heightmap.Biome.Swamp, "Swamp"),
            new KeyValuePair<Heightmap.Biome, string>(Heightmap.Biome.Mountain, "Mountain"),
            new KeyValuePair<Heightmap.Biome, string>(Heightmap.Biome.Plains, "Plains"),
            new KeyValuePair<Heightmap.Biome, string>(Heightmap.Biome.Mistlands, "Mistlands"),
            new KeyValuePair<Heightmap.Biome, string>(Heightmap.Biome.AshLands, "Ashlands"),
            new KeyValuePair<Heightmap.Biome, string>(Heightmap.Biome.DeepNorth, "DeepNorth"),
            new KeyValuePair<Heightmap.Biome, string>(Heightmap.Biome.Ocean, "Ocean"),
        };

        // 出生生态 → Core 表键（未知生态返回 null，宿主据此视作「无 Core 默认」）
        public static string BiomeKey(Heightmap.Biome biome)
        {
            for (int i = 0; i < s_biomeKeys.Length; i++)
            {
                if (s_biomeKeys[i].Key == biome) return s_biomeKeys[i].Value;
            }
            return null;
        }

        // 锚点老家表键 → 生态枚举（表外键返回 false：老家解析不出来就退回出生区间占位，不猜）
        private static bool TryBiomeFromKey(string key, out Heightmap.Biome biome)
        {
            biome = Heightmap.Biome.None;
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < s_biomeKeys.Length; i++)
            {
                if (string.Equals(s_biomeKeys[i].Value, key, StringComparison.Ordinal))
                {
                    biome = s_biomeKeys[i].Key;
                    return true;
                }
            }
            return false;
        }

        // 生态年份区间配置原文（未解析）：Range 与 RollYear 共用同一份 switch，禁止各写一套
        private static void TryGetCfgSpec(Heightmap.Biome biome, out string spec)
        {
            spec = null;
            switch (biome)
            {
                case Heightmap.Biome.Meadows: spec = DouluoPlugin.CfgYearRangeMeadows != null ? DouluoPlugin.CfgYearRangeMeadows.Value : null; break;
                case Heightmap.Biome.BlackForest: spec = DouluoPlugin.CfgYearRangeBlackForest != null ? DouluoPlugin.CfgYearRangeBlackForest.Value : null; break;
                case Heightmap.Biome.Swamp: spec = DouluoPlugin.CfgYearRangeSwamp != null ? DouluoPlugin.CfgYearRangeSwamp.Value : null; break;
                case Heightmap.Biome.Mountain: spec = DouluoPlugin.CfgYearRangeMountain != null ? DouluoPlugin.CfgYearRangeMountain.Value : null; break;
                case Heightmap.Biome.Plains: spec = DouluoPlugin.CfgYearRangePlains != null ? DouluoPlugin.CfgYearRangePlains.Value : null; break;
                case Heightmap.Biome.Mistlands: spec = DouluoPlugin.CfgYearRangeMistlands != null ? DouluoPlugin.CfgYearRangeMistlands.Value : null; break;
                case Heightmap.Biome.AshLands: spec = DouluoPlugin.CfgYearRangeAshlands != null ? DouluoPlugin.CfgYearRangeAshlands.Value : null; break;
                case Heightmap.Biome.DeepNorth: spec = DouluoPlugin.CfgYearRangeDeepNorth != null ? DouluoPlugin.CfgYearRangeDeepNorth.Value : null; break;
                case Heightmap.Biome.Ocean: spec = DouluoPlugin.CfgYearRangeOcean != null ? DouluoPlugin.CfgYearRangeOcean.Value : null; break;
            }
        }

        // 地区年份范围：普通 min/max，精英 min/max（全部可在 [怪物年份] 配置里改）
        public static int[] Range(Heightmap.Biome biome, out int eliteMin, out int eliteMax)
        {
            string ignored;
            return Range(biome, out eliteMin, out eliteMax, out ignored);
        }

        // 重载：额外吐出 cfg 原文（供怪种锚点判「cfg 是否显式」）；旧签名上面委托，dd_yearstat/dd_testyear 等调用点零改动
        public static int[] Range(Heightmap.Biome biome, out int eliteMin, out int eliteMax, out string cfgSpec)
        {
            TryGetCfgSpec(biome, out cfgSpec);
            int min, max, emin, emax;
            if (ParseRange(cfgSpec, out min, out max, out emin, out emax))
            {
                eliteMin = emin; eliteMax = emax;
                return new[] { min, max };
            }
            // 兜底：草地
            eliteMin = 500; eliteMax = 900;
            return new[] { 10, 400 };
        }

        // "10-400,500-900"
        public static bool ParseRange(string spec, out int min, out int max, out int emin, out int emax)
        {
            return MonsterScalingRules.ParseRange(spec, out min, out max, out emin, out emax);
        }

        public static int RollYear(Heightmap.Biome biome, out bool elite)
        {
            // 旧签名保留「生态级采样」语义（dd_yearstat / dd_testyear 不带 prefab 时走这条）：委托给新重载传 null
            return RollYear(biome, null, out elite);
        }

        // 怪种锚点合并（全仓唯一 ApplyAnchor 调用点）：
        //   prefabName 非空 → 按锚点表合并（Cap 钳制 / BiomeLock 吃老家区间）；null/未知 → 直通所在生态区间
        //   优先级（拍板①）：cfg 显式 > 怪种锚点 > 生态默认 > 草地兜底
        //   生态参数透传（2026-12-02 第 2 次拍板）：Cap 只在青青草原钳制，黑森林往上完全直通
        //   老家生态区间不再递归套锚点（锚点属于怪种，老家区间是生态级）
        // 共用口径（S17 ③）：掷年与年份体型归一化（YearBodyScaleFor）都只认这一份四元组，
        // 禁两处各算（否则体型区间会和实际掷年区间漂移）。
        public static void ResolveYearRange(Heightmap.Biome biome, string prefabName,
            out int nmin, out int nmax, out int nemin, out int nemax)
        {
            int emin, emax;
            string cfgSpec;
            var range = Range(biome, out emin, out emax, out cfgSpec);

            // 出生生态的 Core 表键：cfg 显式判定与 Cap 生效判定共用同一份（同语义不得两处各算）
            // 边界：未知/None 生态 → 本值为 null，Range 会回草地兜底区间但 Cap 不生效（键非 Meadows）；
            // 兜底区间本身就是 10-400/500-900，两种取法实际结果相同，不构成行为差异。
            string biomeKey = BiomeKey(biome);

            MonsterAnchor anchor;
            bool hasAnchor = MonsterAnchorRules.TryGetAnchor(prefabName, out anchor);

            // cfg 显式 = 服主把手改的区间与 Core 默认串不等（含只差空格）：显式时锚点整体让位
            string defaultSpec;
            if (!MonsterScalingRules.TryGetDefaultBiomeRange(biomeKey, out defaultSpec)) defaultSpec = null;
            bool cfgExplicit = MonsterAnchorRules.IsExplicitOverride(cfgSpec, defaultSpec);

            // 老家四元组：只对 BiomeLock 且 cfg 未显式时解析（老家 cfg 显式自然优先，走同一套 Range）
            int hmin = range[0], hmax = range[1], hemin = emin, hemax = emax;
            if (hasAnchor && !cfgExplicit && anchor.Kind == MonsterAnchorKind.BiomeLock)
            {
                Heightmap.Biome home;
                if (TryBiomeFromKey(anchor.HomeBiome, out home))
                {
                    int homeEmin, homeEmax;
                    var homeRange = Range(home, out homeEmin, out homeEmax);
                    hmin = homeRange[0]; hmax = homeRange[1]; hemin = homeEmin; hemax = homeEmax;
                }
            }

            MonsterAnchorRules.ApplyAnchor(hasAnchor, anchor, cfgExplicit, biomeKey,
                range[0], range[1], emin, emax,
                hmin, hmax, hemin, hemax,
                out nmin, out nmax, out nemin, out nemax);
        }

        // 老家生态键（与 ResolveYearRange 逐条同口径，供 Boss 精英年份取「下一地区」用）：
        //   cfg 未显式 且 锚点 Kind==BiomeLock 且老家键可反查 → 锚点老家键；否则 → 出生生态键。
        // 禁与 ResolveYearRange 漂移：被召唤到异生态的 Boss 必须按老家（而不是脚下生态）算下一地区。
        private static string ResolveHomeBiomeKey(Heightmap.Biome biome, string prefabName)
        {
            string biomeKey = BiomeKey(biome);
            string cfgSpec;
            TryGetCfgSpec(biome, out cfgSpec);
            string defaultSpec;
            if (!MonsterScalingRules.TryGetDefaultBiomeRange(biomeKey, out defaultSpec)) defaultSpec = null;
            bool cfgExplicit = MonsterAnchorRules.IsExplicitOverride(cfgSpec, defaultSpec);

            MonsterAnchor anchor;
            if (!cfgExplicit && MonsterAnchorRules.TryGetAnchor(prefabName, out anchor)
                && anchor.Kind == MonsterAnchorKind.BiomeLock)
            {
                Heightmap.Biome home;
                if (TryBiomeFromKey(anchor.HomeBiome, out home)) return anchor.HomeBiome;
            }
            return biomeKey;
        }

        // Boss 精英年份（2026-12-20 尘拍板「Boss 精英年份直接生成下一个地区极限年份」＋当日追加口径「极北 Boss 也取最大值」）：
        //   世界 Boss（Core 单源 MonsterAnchorRules.IsWorldBoss）→ year = 目标地区精英区间上限：
        //     有下一地区 → Range(下一地区) 的 emax；无下一地区（极北 Boss JotunWarrior）→ Range(老家自己) 的 emax。
        //   两者都受 cfg 区间覆盖影响，不硬写常量；不打折、不随机、不受 skew 影响。
        //   全部 8 只世界 Boss 精英年份因此都是确定的「极限年」。
        //   非 Boss / 上限非法 → false，调用方照旧 RollWeighted(nemin, nemax)。
        //   生态归属一律按锚点解析后的老家键（不用 biome 参数直接当老家）。
        public static bool TryBossEliteYear(Heightmap.Biome biome, string prefabName, out int year)
        {
            year = 0;
            if (!MonsterAnchorRules.IsWorldBoss(prefabName)) return false;
            string homeKey = ResolveHomeBiomeKey(biome, prefabName);
            // 有下一地区取下一地区；无下一地区（极北 Boss）取老家自己（2026-12-20 追加口径）
            string targetKey = homeKey;
            string nextKey;
            if (MonsterScalingRules.TryGetNextRegionBiome(homeKey, out nextKey)) targetKey = nextKey;
            Heightmap.Biome targetBiome;
            if (!TryBiomeFromKey(targetKey, out targetBiome)) return false;
            int targetEmin, targetEmax;
            Range(targetBiome, out targetEmin, out targetEmax);
            return MonsterAnchorRules.TryResolveBossEliteYear(prefabName, targetEmax, out year);
        }

        public static int RollYear(Heightmap.Biome biome, string prefabName, out bool elite)
        {
            ResolveYearRange(biome, prefabName, out int nmin, out int nmax, out int nemin, out int nemax);
            float chance = DouluoPlugin.CfgEliteChance != null ? DouluoPlugin.CfgEliteChance.Value : MonsterScalingRules.DefaultEliteChance;
            elite = UnityEngine.Random.value < chance;
            if (elite)
            {
                // 世界 Boss 掷中精英：年份直接取「下一地区精英区间上限」（2026-12-20 尘拍板）；非 Boss 照旧随机
                if (TryBossEliteYear(biome, prefabName, out int bossEliteYear)) return bossEliteYear;
                return RollWeighted(nemin, nemax);
            }
            return RollWeighted(nmin, nmax);
        }

        // 偏向低年份的加权随机：year = min + (max-min) * rand^skew
        private static int RollWeighted(int min, int max)
        {
            float skew = DouluoPlugin.CfgYearSkew != null ? DouluoPlugin.CfgYearSkew.Value : MonsterScalingRules.DefaultYearSkew;
            return MonsterScalingRules.RollWeighted(min, max, skew, UnityEngine.Random.value);
        }

        // 年份体型系数（2026-12-17 尘拍板 · S17 ③）：各端按 ZDO 同步的 dd_year / dd_elite 本地算
        // （零新 RPC、零新 ZDO 键）。归一化区间与掷年同源（ResolveYearRange：含 cfg、锚点、草原 Cap），
        // 下限年 -> 1.0、上限年 -> [怪物年份] 年份体型上限（默认 1.25）；
        // 精英时段与年份体型取大不叠乘（×1.15 单源 SummonYearRules.EliteScale）。
        public static float YearBodyScaleFor(Character c, ZDO zdo, int year, bool elite)
        {
            if (year <= 0) return 1f;
            Heightmap.Biome biome = Heightmap.FindBiome(c.transform.position);
            string prefabName = null;
            if (zdo != null && ZNetScene.instance != null)
            {
                GameObject prefab = ZNetScene.instance.GetPrefab(zdo.GetPrefab());
                if (prefab != null) prefabName = prefab.name;
            }
            ResolveYearRange(biome, prefabName, out int nmin, out int nmax, out int nemin, out int nemax);
            int lo = elite ? nemin : nmin;
            int hi = elite ? nemax : nmax;
            float maxScale = DouluoPlugin.CfgYearScaleMax != null ? DouluoPlugin.CfgYearScaleMax.Value : MonsterScalingRules.DefaultYearScaleMax;
            float yearScale = MonsterScalingRules.YearBodyScale(year, lo, hi, maxScale);
            return MonsterScalingRules.CombineBodyScale(yearScale, elite, SummonYearRules.EliteScale);
        }

        public static float HpMult(int year)
        {
            float f = DouluoPlugin.CfgHpCurve != null ? DouluoPlugin.CfgHpCurve.Value : 0.35f;
            return MonsterScalingRules.HpMult(year, f);
        }

        public static float DmgMult(int year)
        {
            float f = DouluoPlugin.CfgDmgCurve != null ? DouluoPlugin.CfgDmgCurve.Value : 0.15f;
            return MonsterScalingRules.DmgMult(year, f);
        }

        // 群系精英生命/伤害倍率（F-06 + F-19，2026-12-20 尘拍板；取代 S19 ② 的全局一律 ×1.5 / ×1.3）：
        // 消费点分别在 PatchGetMaxHealth（HpMult 链）与 CombatPatches.PatchCombatAttackScale（DmgMult 链），
        // 均在「年份 × 词缀」基础上乘算叠加，经 Core 单源 MonsterScalingRules.EliteScaleForBiome：
        //   有下一地区的 7 个群系（Meadows..Ashlands）精英额外倍率 = 1（不再乘 cfg）；
        //   DeepNorth / Ocean / 未知或 None 走 cfg 保底（默认 1.5 / 1.3）；非精英恒 1；非法配置回落 1。
        // biomeKey 来自 DdMonsterInfo.BiomeKey（EnsureInfo 缓存），不在热路径重算生态。
        // 不碰原版星级 m_level；精英经验倍率 2.5 只乘经验不动。
        public static float EliteHpMult(bool elite, string biomeKey)
        {
            float v = DouluoPlugin.CfgEliteHpMult != null ? DouluoPlugin.CfgEliteHpMult.Value : MonsterScalingRules.DefaultEliteHealthMult;
            return MonsterScalingRules.EliteScaleForBiome(elite, biomeKey, v);
        }

        public static float EliteDmgMult(bool elite, string biomeKey)
        {
            float v = DouluoPlugin.CfgEliteDmgMult != null ? DouluoPlugin.CfgEliteDmgMult.Value : MonsterScalingRules.DefaultEliteDamageMult;
            return MonsterScalingRules.EliteScaleForBiome(elite, biomeKey, v);
        }

        public static string TierName(int year)
        {
            return MonsterScalingRules.TierName(year);
        }

        public static Color TierColor(int year)
        {
            if (year < 100) return new Color(0.92f, 0.92f, 0.92f);
            if (year < 1000) return new Color(0.98f, 0.85f, 0.25f);
            if (year < 10000) return new Color(0.75f, 0.4f, 1f);
            if (year < 100000) return new Color(0.35f, 0.35f, 0.4f);
            if (year < 1000000) return new Color(1f, 0.3f, 0.3f);
            // 百万年图标色 = 古铜金亮色变体（保本体 #A96F16 色相 ~36°、提亮 ~1.28×；2026-12-24 尘拍板）
            return new Color(0.85f, 0.63f, 0.28f);
        }

        // 魂环双层视觉的档位配色（工单 10 终版 §B.3：深艳提纯 RGB 不变 + 高不透明 Alpha 0.92~0.96，草地透出率压至 ~5%）：
        // S19 ③（2026-12-17 尘拍板「头顶年限字色 = 魂环颜色」）起，六组浮点唯一真源搬入 Core
        // MonsterYearColorRules（头顶文字 / 地面悬浮标签 / 地面悬浮名均取这一份）；本函数仅作 Unity Color 适配壳。
        // TierColor（背包图标）其余五档有意独立不动；百万年档已按 2026-12-24 尘拍板改古铜金亮色变体 (0.85, 0.63, 0.28)（保 #A96F16 色相）。
        // RingGlowColor（光晕）仅百万年档光晕亮线按 2026-12-24 尘拍板改 #FFD86B（古铜金亮线），其余五档不动。
        public static Color RingBodyColor(int year)
        {
            MonsterYearColorRules.RingBodyRgba(year, out float r, out float g, out float b, out float a);
            return new Color(r, g, b, a);
        }

        // 贴身锐利核心色：加色 glow 层直写 _Color（不乘 legacy 2×），随环带核心线透出锐利纯色
        public static Color RingGlowColor(int year)
        {
            if (year < 100) return new Color(0.62f, 0.82f, 1.00f, 0.66f);
            if (year < 1000) return new Color(1.00f, 0.88f, 0.22f, 0.66f);
            if (year < 10000) return new Color(0.82f, 0.32f, 0.96f, 0.68f);
            if (year < 100000) return new Color(0.58f, 0.18f, 0.80f, 0.70f);
            if (year < 1000000) return new Color(1.00f, 0.16f, 0.10f, 0.68f);
            // 百万年光晕亮线 = #FFD86B（RGB 255,216,107；配合本体古铜金 #A96F16，2026-12-24 尘拍板）
            return new Color(1.00f, 0.847f, 0.420f, 0.66f);
        }

        public static string YearText(int year, bool elite)
        {
            return MonsterScalingRules.YearText(year, elite);
        }

        // 原版血条名字前面的富文本前缀（名字保持在最后，例如「精英 258年 雷电 鬓猪」）：
        // - 年份按档位配色（S19 ③ 起与魂环本体同源：HudTierColor → RingBodyColor；万年墨黑 #09060F）
        // - 词缀用接近原版次要文字的浅灰蓝 #B9C7D9，不加「词缀」二字
        public static string BuildHudPrefix(int year, bool elite, string affixText)
        {
            if (year <= 0) return "";
            var sb = new System.Text.StringBuilder();
            if (elite) sb.Append("<color=#FFCF4D>精英</color> ");
            sb.Append("<color=#").Append(ColorHex(HudTierColor(year))).Append('>')
              .Append(year.ToString("N0")).Append("年</color>");
            if (!string.IsNullOrEmpty(affixText))
                sb.Append(" <color=#B9C7D9>").Append(affixText).Append("</color>");
            return sb.ToString();
        }

        // 文字用的档位配色（S19 ③ 2026-12-17 尘拍板「头顶年限字色 = 掉落魂环颜色」）：
        // 保留函数壳（既有调用点无需改）改为转调唯一真源魂环本体色 RingBodyColor；旧亮色表已删。
        // ⚠ 万年档本体为墨黑 #09060F，暗背景可读性归端内验收专项（是否加描边/亮度下限待尘拍板，未自行加）。
        public static Color HudTierColor(int year)
        {
            return RingBodyColor(year);
        }

        public static string ColorHex(Color c)
        {
            try { return ColorUtility.ToHtmlStringRGB(c); }
            catch { return "FFFFFF"; }
        }

        // 读取/生成怪物年份（只由 ZDO owner 生成并同步）
        public static DdMonsterInfo EnsureInfo(Character c)
        {
            if (c == null || c is Player) return null;
            var info = c.GetComponent<DdMonsterInfo>();
            if (info != null && info.Init) return info;

            var nv = c.GetComponent<ZNetView>();
            if (nv == null || !nv.IsValid()) return null;
            var zdo = nv.GetZDO();
            if (zdo == null) return null;

            int year = zdo.GetInt("dd_year", 0);
            bool elite = zdo.GetBool("dd_elite", false);
            // 生态在本方法内取一次：owner 用它掷年，所有端都把它缓存进 info.BiomeKey（群系精英倍率消费点只读缓存）
            Heightmap.Biome biome = Heightmap.FindBiome(c.transform.position);
            if (year <= 0)
            {
                if (!nv.IsOwner()) return null;
                // prefab 内部名（ZNetScene 注册键）——禁用本地化名字 token，也不做实例名去后缀：
                // 取的是**预制体资产名**（GetPrefab(hash) 拿到的是 prefab 本身，不是场景实例）。
                // 如实说明：工单写的 ZNetScene.GetPrefabName(hash) 在assembly_valheim.dll 里不存在
                //（只有 ZNetScene.GetPrefabNames()/GetPrefabHash(string)；ZNetView.GetPrefabName 是 private），
                // 故按现有已用过的真实 API 走 GetPrefab(hash).name（同 ConsoleCommands.cs:4177-4178 写法）。
                string prefabName = null;
                if (ZNetScene.instance != null)
                {
                    GameObject prefab = ZNetScene.instance.GetPrefab(zdo.GetPrefab());
                    if (prefab != null) prefabName = prefab.name;
                }
                year = RollYear(biome, prefabName, out elite);
                zdo.Set("dd_year", year);
                zdo.Set("dd_elite", elite);
                zdo.Set("dd_affix", Affix.ToCsv(Affix.Roll(year, elite)));
            }

            if (info == null) info = c.gameObject.AddComponent<DdMonsterInfo>();
            info.Year = year;
            info.Elite = elite;
            info.BiomeKey = BiomeKey(biome);
            info.AffixCsv = zdo.GetString("dd_affix", "");
            info.Init = true;
            if (info.CachedAffix != info.AffixCsv) info.RefreshCache();
            info.RefreshHudText();

            if (!info.Scaled)
            {
                info.Scaled = true;
                try
                {
                    // 体型缩放单源（S17 ③）：年份体型（线性至 [怪物年份] 年份体型上限）与精英体型
                    // （SummonYearRules.EliteScale = ×1.15，尘 2026-12-03 拍定）取大不叠乘，由 YearBodyScaleFor 统一算。
                    float bodyScale = YearBodyScaleFor(c, zdo, info.Year, info.Elite);
                    if (!Mathf.Approximately(bodyScale, 1f)) c.transform.localScale = c.transform.localScale * bodyScale;
                    float sp = Affix.SpeedMultiplier(info.AffixCsv);
                    if (!Mathf.Approximately(sp, 1f)) c.m_speed *= sp;
                }
                catch { }
            }
            return info;
        }

        // 调试靶怪年份净化（怪物年份二期 issue 02，拍板②）：年份在 Instantiate 内 Awake 就已经掷好并写进 ZDO，
        // 宿主只能**生成后**清。拍板字面是「清 dd_year + 摘 DdMonsterInfo」，但真摘组件有个实测陷阱：
        // RewardKill 的兜底条件是 `info == null || info.Year <= 0`，缺组件时击杀瞬间会走 EnsureInfo 兜底**重掷年份**再掉环。
        // 故按 spec §9.1 已申报的实现细化走「置零墓碑」：Year=0 / Init=true，一个墓碑同时封死四条消费链——
        //   链1 EnsureInfo 早退（本文件 `if (info != null && info.Init) return info;`）：兜底调用原样返回墓碑、永不重掷；
        //   链2 PatchGetMaxHealth（要求 info != null && info.Year > 0）：不再乘 HpMult，面板血量恰为指定 hp；
        //   链3 PatchGetHoverName（info.Year <= 0 早退）：头顶不再显示年份/词缀前缀；
        //   链4 RewardKill（info.Year > 0 闸）：不掉魂环/魂骨，走现成「没有年份，未掉环」日志分支。
        // 唯一调用方 = dd_spawndummy（ConsoleCommands.DdSpawnDummy），且必须**先于 SetMaxHealth/SetHealth**
        //（顺序类缺陷由 tests/SummonYearRulesTests.SourceLock_PurgeBeforeSetHealth 钉住）。
        public static void PurgeYearForDebugDummy(Character c)
        {
            if (c == null) return;

            // 1) 先把 Awake 期间已应用的乘算除回去（精英体型 / 词缀移速），否则靶怪仍是「放大 + 变速」的残影。
            //    恢复因子单源在 Core（SummonYearRules.ComputePurgeRestore），宿主只做除法，不另抄系数。
            var info = c.GetComponent<DdMonsterInfo>();
            if (info != null && info.Init)
            {
                var nvRestore = c.GetComponent<ZNetView>();
                var zdoRestore = nvRestore != null && nvRestore.IsValid() ? nvRestore.GetZDO() : null;
                float yearScale = YearBodyScaleFor(c, zdoRestore, info.Year, info.Elite);
                SummonYearRules.ComputePurgeRestore(info.Elite, yearScale, info.AffixCsv, out float scaleDiv, out float speedDiv);
                try
                {
                    if (scaleDiv > 0f && !Mathf.Approximately(scaleDiv, 1f)) c.transform.localScale = c.transform.localScale / scaleDiv;
                    if (!Mathf.Approximately(speedDiv, 1f)) c.m_speed /= speedDiv;
                }
                catch (Exception e)
                {
                    // 不静默吞：净化失败会在端内表现为「靶怪仍放大/仍变速」，必须留下可查的日志
                    DouluoPlugin.Log.LogWarning("[Dummy] purge restore failed: " + e.Message);
                }
            }

            // 2) 墓碑：Awake 未及掷年（客机 ZDO 未就绪 → EnsureInfo 返回 null、无组件）也要预置，
            //    否则后续任何一次 EnsureInfo 都会给靶怪补掷年份。
            if (info == null) info = c.gameObject.AddComponent<DdMonsterInfo>();
            info.Year = 0;
            info.Elite = false;
            info.AffixCsv = "";
            info.Init = true;      // 链1：EnsureInfo 早退，永不重掷
            info.Scaled = true;    // 已按「无精英无词缀」处理过，挡 EnsureInfo 的 Scaled 块再次放大
            info.RefreshCache();   // 缓存放回 1 倍 + 空词缀文本 + 空 HUD 前缀（BuildHudPrefix 对 Year<=0 返回空串）

            // 3) 摘掉延迟重试组件：防客机 10 秒窗口内 DdMonsterInit 把年份「补」回来（组件本体逻辑与窗口零改动）
            var pending = c.GetComponent<DdMonsterInit>();
            if (pending != null) UnityEngine.Object.Destroy(pending);

            // 4) ZDO 三键清零同步客机（dd_year=0 属「未掷」现值域：零新键、零第四键、非换包边界）
            var nv = c.GetComponent<ZNetView>();
            if (nv != null && nv.IsValid())
            {
                var zdo = nv.GetZDO();
                if (zdo != null)
                {
                    zdo.Set("dd_year", 0);
                    zdo.Set("dd_elite", false);
                    zdo.Set("dd_affix", "");
                }
            }
        }
    }

    // 攻防战斗伤害补丁（Character.Damage / RPC_Damage / ApplyDamage）已统一收口至 CombatPatches.cs
    // 套装自适应：武魂护甲视为「万能套装件」，补齐其余真实套装件
    [HarmonyPatch(typeof(Humanoid), "GetSetCount")]
    public static class PatchGetSetCount
    {
        static void Postfix(Humanoid __instance, string setName, ref int __result)
        {
            try
            {
                if (__instance != Player.m_localPlayer) return;
                if (string.IsNullOrEmpty(setName)) return;
                if (!SkillSystem.HasSoulArmor) return;
                var inv = __instance.GetInventory();
                if (inv == null) return;
                var items = inv.GetAllItems();
                int soulArmors = 0;
                bool hasPiece = false;
                int setSize = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it == null || it.m_shared == null || !it.m_equipped) continue;
                    bool isSoul = it.m_customData != null && it.m_customData.ContainsKey("dd_soulbound");
                    var t = it.m_shared.m_itemType;
                    bool isArmorSlot = t == ItemDrop.ItemData.ItemType.Helmet || t == ItemDrop.ItemData.ItemType.Chest || t == ItemDrop.ItemData.ItemType.Legs;
                    if (isSoul && isArmorSlot) { soulArmors++; continue; }
                    if (!isSoul && it.m_shared.m_setName == setName)
                    {
                        hasPiece = true;
                        setSize = it.m_shared.m_setSize;
                    }
                }
                if (!hasPiece || setSize <= 1) return;
                if (soulArmors != 1) return;
                if (__result == setSize - 1) __result += 1;
            }
            catch (Exception e)
            {
                // 不静默吞（E1）：补丁抛异常时套装自适应会静默失效（面板仍显示少 1 件）⇒ 留下可查日志
                DouluoPlugin.Log.LogWarning("PatchGetSetCount failed: " + e.Message);
            }
        }
    }

    // 盾武魂：弹反成功时反击（B10：原版定时弹反 OR mod 弹反窗口；必须是盾+有体力；
    // 同一次受击去重防两个入口双发；弹字按 1 秒窗节流。共用实现单源见 ShieldParryCounter）
    [HarmonyPatch(typeof(Humanoid), "BlockAttack")]
    public static class PatchBlockAttack
    {
        // 招架证据必须在 Prefix 采样：m_blockTimer / 体力在 BlockAttack 执行中或之后可能已变化。
        static void Prefix(Humanoid __instance, Character attacker, out bool __state)
        {
            __state = ShieldParryCounter.SampleTimedBlockParry(__instance, attacker);
        }

        static void Postfix(Humanoid __instance, HitData hit, Character attacker, bool __result, bool __state)
        {
            try
            {
                if (!__result || attacker == null || !__state) return;
                ShieldParryCounter.TryTriggerShieldCounter(__instance, hit, attacker, SoulState.Local, __state);
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(Character), "Awake")]
    public static class PatchCharacterAwake
    {
        static void Postfix(Character __instance)
        {
            try
            {
                if (__instance is Player) return;
                var info = MonsterYear.EnsureInfo(__instance);
                if (info != null && info.Year > 0)
                {
                    __instance.SetHealth(__instance.GetMaxHealth());
                    return;
                }
                // 联机客机 Awake 时 ZDO/年份尚未就绪（EnsureInfo 返回 null）：
                // 只要身上有 ZNetView（真实联网实体）且还没挂过，就补一个延迟初始化组件，10 秒窗口内继续重试
                bool hasNetView = __instance.GetComponent<ZNetView>() != null;
                bool alreadyAttached = __instance.GetComponent<DdMonsterInit>() != null;
                if (MonsterInitRules.ShouldAttachDelayedInit(info == null, hasNetView, alreadyAttached))
                {
                    __instance.gameObject.AddComponent<DdMonsterInit>();
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("MonsterYear Awake failed: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(Character), "GetMaxHealth")]
    public static class PatchGetMaxHealth
    {
        static void Postfix(Character __instance, ref float __result)
        {
            try
            {
                if (__instance is Player)
                {
                    if (__instance != Player.m_localPlayer) return;
                    var soul = SoulState.Local;
                    if (soul != null)
                    {
                        // 被动单源化（记债①）：被动生命加成只走下方账本 MaxHpPct/MaxHpFlat，旧镜像门控恒为 0 已删
                        float baseHpPct = soul.AffixHpPct + soul.BoneHpPct;
                        float statusHpPct = soul.Ledger.GetStat(StatusStat.MaxHpPct, Time.time);
                        float statusHpFlat = soul.Ledger.GetStat(StatusStat.MaxHpFlat, Time.time);
                        __result = CombatPipeline.ComputePlayerMaxHealth(__result, baseHpPct, statusHpPct, statusHpFlat);
                    }
                    return;
                }
                var info = __instance.GetComponent<DdMonsterInfo>();
                if (info != null)
                {
                    // 墓碑链不变：Year<=0（召唤体 / 调试靶怪）不乘年份 HpMult
                    if (info.Year > 0) __result *= info.HpMult;
                    // 群系精英生命倍率（F-06 + F-19：有下一地区的 7 群系 = 1；DeepNorth/Ocean/未知走 cfg 保底；Year<=0 墓碑链不乘）
                    if (info.Year > 0 && info.Elite) __result *= MonsterYear.EliteHpMult(info.Elite, info.BiomeKey);
                    // M1-b（B4）：质量倍率独立通道——召唤体 Year=0 也要乘；普通怪 QualityMult 恒 1（零变化）
                    if (info.QualityMult != 1f) __result *= info.QualityMult;
                    return;
                }
                // M1-b（B4）：客机非 owner 的召唤体没有 DdMonsterInfo（EnsureInfo 对 dd_year<=0 的客机直接
                // return null）⇒ 从 ZDO 回读 owner 写入的非持久质量键（dd_quality），两端血条上限一致。
                var nv = __instance.GetComponent<ZNetView>();
                if (nv != null && nv.IsValid())
                {
                    ZDO zdo = nv.GetZDO();
                    if (zdo != null)
                    {
                        float quality = zdo.GetFloat(SummonUnitRuntime.ZdoQualityKey, 1f);
                        if (quality != 1f) __result *= quality;
                    }
                }
            }
            catch { }
        }
    }

    // 满血进身缺陷修复（M5-03 S6，M5-15 扩附体期，M8 点数池波扩到任意生命加值）：
    // 真身期 OR 兽附体期 **OR 账本 MaxHpPct/MaxHpFlat > 0** 时，原版 SetMaxHealth(原始食物值) 会用原始值把当前健康钳回
    // （绕过 Mod GetMaxHealth 补丁），导致进身/附体瞬间与持续期被误扣血。点数池波把兽/Boss 生命改为**定值**
    // MaxHpFlat，器武魂甲/盾模板也开始写定值血（form:weapon:hp）——门禁只看形态会漏掉器武魂，因此改成
    // 「形态 OR 账本有生命加值」二选一（判据纯函数：CombatPipeline.ShouldGuardSetMaxHealth）。
    // 前缀采样「被钳前的当前血量」，后缀在钳低后恢复到 min(钳前血量, Mod GetMaxHealth())——只抬回被
    // 误钳掉的部分（进身/附体=回满、受伤后食物 tick=保额不越界），绝不从受伤态回满，也绝不改 ZDO 原始 max。
    [HarmonyPatch(typeof(Character), "SetMaxHealth")]
    public static class PatchSetMaxHealth
    {
        static void Prefix(Character __instance, ref float __state)
        {
            __state = -1f;
            try
            {
                if (!(__instance is Player) || __instance != Player.m_localPlayer) return;
                var soul = SoulState.Local;
                if (soul == null) return;
                float maxHpPct = soul.Ledger.GetStat(StatusStat.MaxHpPct, Time.time);
                float maxHpFlat = soul.Ledger.GetStat(StatusStat.MaxHpFlat, Time.time);
                if (!CombatPipeline.ShouldGuardSetMaxHealth(soul.TrueBodyUntil > Time.time, BeastForm.Active, maxHpPct, maxHpFlat))
                {
                    return;
                }
                __state = __instance.GetHealth();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("MonsterYear SetMaxHealth prefix failed: " + e.Message);
            }
        }

        static void Postfix(Character __instance, float __state)
        {
            try
            {
                if (__state < 0f) return;
                if (!(__instance is Player) || __instance != Player.m_localPlayer) return;
                float modMax = __instance.GetMaxHealth();
                float restore = Mathf.Min(__state, modMax);
                if (restore > __instance.GetHealth())
                {
                    __instance.SetHealth(restore);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("MonsterYear SetMaxHealth postfix failed: " + e.Message);
            }
        }
    }

    // 远程队友头顶血条比例同步：消费玩家 ZDO 轻量同步的 dd_vis_hp（HealthRatio），
    // 解决本地无法读到远程队友 Mod 加成后实际最大生命导致队友血条长期显示满血的问题（本地玩家与怪物不改）。
    [HarmonyPatch(typeof(Character), "GetHealthPercentage")]
    public static class PatchGetHealthPercentage
    {
        static void Postfix(Character __instance, ref float __result)
        {
            try
            {
                var player = __instance as Player;
                if (player == null || player == Player.m_localPlayer) return;
                float resolved;
                if (CoopSyncManager.TryResolveRemotePlayerHealthRatio(player, __result, out resolved))
                {
                    __result = resolved;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] GetHealthPercentage failed: " + e.Message);
            }
        }
    }
}
