using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 全面工坊化 · 波 0 · S3：CSV 运行时退役门（规格 full-forge-wave0-spec.md §4.2 / §4.4 / §4.5，
    // 分叉 D3「运行时排除」/ D4「计划注册前一行 + 第二入口同滤」）。
    //
    // 口径：**56 个武魂（全部武魂）**的 CSV 主动行**运行时不再进池 / 不注册计划 / 不进显示目录**——
    //   ① 20 个器武魂（W01–W08 / W10–W13 / W15–W22，波 0 S3 原口径 + W22 灵肴鼎落库波扩入）；
    //   ② 28 个兽武魂（B01–B28，兽落库前置片：252 条兽技以 `Bxx_Ayya` 形态进内置库，旧 CSV 行必须同时退，
    //      否则同一技能在池里双份、真身映射二选一，详见下方 RetiredWuhunIds 注释）；
    //   ③ 8 个 S 系 Boss 武魂（S01–S08，S 系落库波：72 条主动技以 `Sxx_A0ya` 形态进内置库，旧 CSV 行同口径退）。
    // 数据文件一个字节都不动（D3：物理删行会打爆 `ValidateCoverage` 的 56 武魂 × 1..9 覆盖门，
    // 并连带 171 被动行 + 342 表现行 + WuhunData / 图鉴 / 掉落面，远超本片）。
    // 生效行数 = (55 × 9 + W22 十行) − 1 豁免 = 505 − 1 = **504**（505 − 504 = **1** 留池 = 豁免行 `W10_A03` 一条）。
    //
    // 三面同排除的落点（D4：只做一处 = 假退役，老档按 id 仍能把 CSV 版放出来）：
    //   ① 授予池      SkillSystem.Pool（同一批过滤后行 → Catalog.Definitions 填充）
    //   ② 计划表      SkillPrimitiveRunner.RegisterDefinitions(activeRows) **之前一行**
    //   ③ 显示目录    SkillCatalog.CreateFromV2Rows(activeRows, …)（同一批过滤后行）
    //   ④ 第二入口    SkillPrimitiveRunner.TryLoadDefinitionsFromCsv（F48：解析失败早退路径不走 ②，会复活退役行）
    // 本类只提供**判据单源 + 纯函数**：不读盘、不写盘、不打日志、无静态可变状态。
    // ============================================================================================

    /// <summary>
    /// 运行时退役清单（武魂维度）+ 豁免清单（skill_id 维度，与退役维度正交）+ 过滤纯函数
    /// + **被动池侧退役清单**（skill_id 维度：S4 起 9 项，被动 504 批扩到 CSV 全量 504 行；口径「一断两留」）。
    /// 唯一消费点是两个宿主注册落点（<c>SkillSystem.EnsureLoaded</c> 与
    /// <c>SkillPrimitiveRunner.TryLoadDefinitionsFromCsv</c>）；被动池侧谓词 <see cref="IsRetiredPassiveSkill"/>
    /// 的唯一消费点是 <c>SkillSystem.EnsureLoaded</c> 的 Pool 装配循环（锁：
    /// <c>tests/PassiveW22LandingTests.PoolSideFilter_LockedInHost</c>）。主动面锁在
    /// <c>SkillBaselineWiringLockTests.Lock_PassiveUnaffected_AndSecondEntry</c>（L2 白名单）。
    /// </summary>
    public static class SkillBaselineRetirementRules
    {
        /// <summary>
        /// 运行时退役的武魂编号：**56 项**（28 兽 + 8 S 系 Boss + 20 器），Ordinal 升序（`B` &lt; `S` &lt; `W`）。
        /// **器 20**：W01–W08 / W10–W13 / W15–W22。无 W09 / W14 — W09 属「编号永久退役」
        /// （wuhun.csv 覆盖校验的跳域名单，见 <see cref="FourCsvValidator.PermanentlyRemovedWuhunIds"/>）、
        /// W14 从不存在（器武魂编号跳 09/14）。
        /// **W22 灵肴鼎（2026-12-07 W22 落库波扩入）**：波 0 P1 原口径是「10 行留 CSV」，本波把 10 条主动技以
        /// `W22_A0Na` 形态写进内置库后，CSV 旧行（无后缀）必须与兽技同口径同时退 —— 否则同一槽两条定义
        /// （旧 id 无后缀 + 新 id 带 a）会一起进池，七条被动行 `W22_P01a..P09a` 则因被动面不受本门管辖照旧留 CSV。
        /// 唯一授来源随之变成内置库；W22 的**被动 9 条不在本集合的判据面内**（本类只滤主动行）。
        /// **兽 28**：B01–B28 连续无跳号（wuhun.csv 逐只 9 行，B 系合计 252 行）。兽落库（252 条）把兽技以
        /// `Bxx_Ayya` 形态写进内置库；旧 CSV 行若仍注册，同一个槽会出现**两条定义**（旧 id 无后缀 + 新 id 带 a），
        /// 真身映射与抽签池各挑一条 ⇒ 数值/表现/授权三处打架。故兽技与器武魂同口径：CSV 旧行整批运行时退役，
        /// 唯一授来源 = 内置库。真身映射（`TrueBodyInputRules.BuildMaps`）同批对齐到 `Bxx_Ayya`，
        /// 两边 id 由 `TrueBodyInputRulesTests.BuildMaps_GapAndMechanicShape_Unchanged`（S 段见
        /// `BuildMaps_SBossSlots_NeverBindEmpowerRows`）互锁。
        /// **S 系 8 只（2026-12-07 S 系落库波扩入）**：72 条主动技以 `Sxx_A0ya` 形态进内置库（1010 → 1082 条），
        /// 旧 CSV 行（`Sxx_A0y` 无后缀）与兽技同口径必须同时退 —— 否则同一槽两条定义（旧 id 无后缀 + 新 id 带 a）
        /// 一起进池。真身映射（`TrueBodyInputRules.BuildMaps`）同批对齐到 `Sxx_A0ya`，且 S 段**避开 #1/#7 两条
        /// empower 技**（怪物侧 empower 天然无效，见该表注释）。
        /// 口径：(55 × 9 + W22 十行) − 1 豁免 = 505 − 1 = 504 行生效退役（505 − 504 = 1 留池 = `W10_A03`）。
        /// </summary>
        public static readonly string[] RetiredWuhunIds =
        {
            // 兽 28（B01–B28；B09/B12/B13/B21/B22/B24 在随机池黑名单内，但**已存在的老档仍能持有**，
            //  且兽落库 252 条对这 28 只无遗漏 ⇒ 退役口径必须按「全部 28 只」而不是「22 只有映射的」）。
            "B01", "B02", "B03", "B04", "B05", "B06", "B07", "B08", "B09", "B10", "B11", "B12", "B13", "B14",
            "B15", "B16", "B17", "B18", "B19", "B20", "B21", "B22", "B23", "B24", "B25", "B26", "B27", "B28",
            // S 系 8（S01–S08 冰霜龙母 / 赤血灵鹿等 8 只 Boss；S 系落库波 2026-12-07：72 条主动技以 `Sxx_A0ya`
            //  进内置库 ⇒ CSV 旧行整批退。**全部武魂至此退役**：56/56。）
            "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08",
            // 器 20（W01–W08 / W10–W13 / W15–W22；无 W09/W14；W22 由本落库波扩入）。
            "W01", "W02", "W03", "W04", "W05", "W06", "W07", "W08",
            "W10", "W11", "W12", "W13",
            "W15", "W16", "W17", "W18", "W19", "W20", "W21", "W22"
        };

        /// <summary>
        /// 豁免行：退役集合内**仍保留注册**的 skill_id，当前恰 1 条 —— <c>W10_A03</c>（冰锥）。
        /// 原因（规格 B4 / F47）：S04 冰霜龙母真身弹幕借用链 —— <c>TrueBodyInputRules.BuildMaps</c> 里
        /// <c>Put4("S04", …)</c> 把 <c>S04_volley</c>（冰晶弹幕）的借用计划写成 <c>W10_A03</c>（不写行号：随兽段
        /// id 对齐会漂），消费端
        /// <c>src/BossMechanicRuntime.cs:254/618/630</c> 三条 <c>TryGetPlan</c> 依赖它；
        /// 退役它 = S04 真身弹幕「借用计划缺失 + 伤害载体未解析」。
        /// 与退役维度**正交**：豁免按 skill_id 单列，只放行这一行，不放行整个 W10 武魂。
        /// **P6 收回时点已到（S 系落库波 2026-12-07）但豁免仍留**：S 系 72 条已进内置库、S01–S08 全部退役，
        /// 然而 S04 冰晶弹幕（`S04_volley`）**仍按本行借伤害计划**（新库 72 条全是兽模板九槽，无「空中扇射弹幕」
        /// 载体可替），故这一行是全表唯一留池行（505 − 504 = 1）。改绑到 S04 自有 id 属下一片「S 系真身机制档重绑」
        /// 的范围；届时本条与 C3 用例（<c>ExemptSkillIds_ExactlyOne_AndRetired</c>）同时收紧（删项 + 用例改断言空表）。
        /// </summary>
        public static readonly string[] ExemptSkillIds = { "W10_A03" };

        /// <summary>
        /// 判据单源：该武魂编号是否属于运行时退役集合。Trim + Ordinal；null/空恒 false
        /// （空武魂 id 的旧档条目不属于本集合，交给它自己的解析兜底，不得借退役消息误报）。
        /// </summary>
        public static bool IsRetiredWuhun(string wuhunId)
        {
            if (string.IsNullOrEmpty(wuhunId)) return false;
            string id = wuhunId.Trim();
            if (id.Length == 0) return false;
            for (int i = 0; i < RetiredWuhunIds.Length; i++)
            {
                if (string.Equals(RetiredWuhunIds[i], id, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>判据单源：该 skill_id 是否属于豁免保留行。Trim + Ordinal；null/空恒 false。</summary>
        public static bool IsExempt(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            string id = skillId.Trim();
            if (id.Length == 0) return false;
            for (int i = 0; i < ExemptSkillIds.Length; i++)
            {
                if (string.Equals(ExemptSkillIds[i], id, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 纯函数：滤掉退役武魂的主动行（豁免行保留），返回**新表**（不改入参）。
        /// · null/空输入不抛：返回空表 + <paramref name="removed"/> = 0（调用点都在加载热路径，不得因空表炸掉注册）；
        /// · 幂等：对已过滤结果再过滤一次，removed = 0、条数不变（C6 锁）；
        /// · 先判豁免再判退役：两维正交，豁免只放行一条行。
        /// 不做其他净化（null 行原样保留、不重排、不改字段）——本函数只负责退役这一个判据，
        /// 任何附加清洗都会变成第二套「什么算有效行」的判据。
        /// </summary>
        public static List<ActiveSkillRowV2> FilterRetired(List<ActiveSkillRowV2> rows, out int removed)
        {
            removed = 0;
            var kept = new List<ActiveSkillRowV2>();
            if (rows == null) return kept;
            for (int i = 0; i < rows.Count; i++)
            {
                ActiveSkillRowV2 row = rows[i];
                if (row != null && IsRetiredWuhun(row.WuhunId) && !IsExempt(row.SkillId))
                {
                    removed++;
                    continue;
                }
                kept.Add(row);
            }
            return kept;
        }

        // ============================================================================================
        // 被动面：CSV 504 行被动（56 武魂 × 9 槽）的**池侧**退役
        //   · 被动入池波 S4：先退 W22 的 9 行（规格 passive-pool-spec §3 / 附录 C）
        //   · 被动 504 批 B 片（2026-12-07）：扩到 CSV 全量 504 行（V3 侧 495 条 + S4 的 9 条 = 504 条 `id+a`）
        //
        // 与上面主动面「四面同断」的口径差异（必读，防后来者按主动口径「补齐四面」把老档打死）：
        //   主动技老档能按 id 直接放出 CSV 版，所以池 / 计划 / 显示 / 四路回落四面都得断；
        //   被动**没有施放面**（计划表不存在），剩下的三面：
        //     · 池（取得面）  → 必须断（不断 = 同名双份可抽：V3 `X_PYYa` + CSV `X_PYY`，一只武魂 9 槽翻倍）
        //     · 行表（效果面）→ 必须留（老档已学 `X_PYY` 靠行表解析，过滤 = 被动静默消失且无法重新获得）
        //     · 显示（名称/描述/预览）→ 必须留（同上，Catalog 只做显示/回查，不具备授予能力）
        // 所以本面的口径是「**一断两留**」。被动的唯一取得路径是抽签池（GrantFromRingCore → PoolOf +
        // CustomEntriesOf），所以「池侧断」= 取得面断，其余两面保留是**刻意**，不是漏做。
        //
        // 清单是 skill_id 维度（不是武魂维度）：W22 的 10 条主动由上面的 `RetiredWuhunIds`（武魂维度）退，
        // 两条判据正交；按 skill_id 精确匹配 ⇒ 服主改 CSV/新增行不会被误伤（R5）。
        // CSV 字节零变化（不物理删行）：`FourCsvValidator.ExpectedPassiveCount=504` + 56 武魂×9 槽覆盖门
        // + Gate f 文档同步 + 四表指纹 四重约束都要求行表原样在。
        // ============================================================================================

        /// <summary>
        /// 池侧退役的被动 skill_id：**504 项** = `data/passive_skill_defs.csv` 的**全部**被动行
        /// （56 武魂 × 9 槽；CSV 旧行 = 无后缀形态），Ordinal 升序、零重复。
        /// 对应内置库里的 `id + "a"`：S4 的 `W22_P01a` … `W22_P09a` 9 条 + 504 批的 495 条 = 504 条 V3 被动，
        /// 两边逐条一一映射。互锁用例：
        /// <c>SkillBaselineRetirementTests.RetiredPassiveIds_AllLandInLibrary_WithSuffixAndDefVersion2</c>
        /// （防「退了没进」与「新老双份」）、
        /// <c>SkillBaselineRetirementTests.RetiredPassiveSkillIds_AllCsvRowsUniquelyAndOrdinal</c>（防清单与 CSV 漂移）。
        /// <para><b>【504 批 · 2026-12-07】9 → 504，不是 513</b>：派单口径写「9 + 504」，那是**重复计数** ——
        /// CSV 的 504 行本就包含 W22 那 9 行，两个集合是包含关系不是并列关系，去重后 = 504。
        /// 实测：清单 504 项 ⇔ CSV 504 行（双射），内含旧 9 项；若真写 513 会有 9 个重复项，
        /// 既过不了「零重复」锁，也让判据表白长 9 行。</para>
        /// </summary>
        public static readonly string[] RetiredPassiveSkillIds =
        {
            "B01_P01", "B01_P02", "B01_P03", "B01_P04", "B01_P05", "B01_P06", "B01_P07", "B01_P08",
            "B01_P09", "B02_P01", "B02_P02", "B02_P03", "B02_P04", "B02_P05", "B02_P06", "B02_P07",
            "B02_P08", "B02_P09", "B03_P01", "B03_P02", "B03_P03", "B03_P04", "B03_P05", "B03_P06",
            "B03_P07", "B03_P08", "B03_P09", "B04_P01", "B04_P02", "B04_P03", "B04_P04", "B04_P05",
            "B04_P06", "B04_P07", "B04_P08", "B04_P09", "B05_P01", "B05_P02", "B05_P03", "B05_P04",
            "B05_P05", "B05_P06", "B05_P07", "B05_P08", "B05_P09", "B06_P01", "B06_P02", "B06_P03",
            "B06_P04", "B06_P05", "B06_P06", "B06_P07", "B06_P08", "B06_P09", "B07_P01", "B07_P02",
            "B07_P03", "B07_P04", "B07_P05", "B07_P06", "B07_P07", "B07_P08", "B07_P09", "B08_P01",
            "B08_P02", "B08_P03", "B08_P04", "B08_P05", "B08_P06", "B08_P07", "B08_P08", "B08_P09",
            "B09_P01", "B09_P02", "B09_P03", "B09_P04", "B09_P05", "B09_P06", "B09_P07", "B09_P08",
            "B09_P09", "B10_P01", "B10_P02", "B10_P03", "B10_P04", "B10_P05", "B10_P06", "B10_P07",
            "B10_P08", "B10_P09", "B11_P01", "B11_P02", "B11_P03", "B11_P04", "B11_P05", "B11_P06",
            "B11_P07", "B11_P08", "B11_P09", "B12_P01", "B12_P02", "B12_P03", "B12_P04", "B12_P05",
            "B12_P06", "B12_P07", "B12_P08", "B12_P09", "B13_P01", "B13_P02", "B13_P03", "B13_P04",
            "B13_P05", "B13_P06", "B13_P07", "B13_P08", "B13_P09", "B14_P01", "B14_P02", "B14_P03",
            "B14_P04", "B14_P05", "B14_P06", "B14_P07", "B14_P08", "B14_P09", "B15_P01", "B15_P02",
            "B15_P03", "B15_P04", "B15_P05", "B15_P06", "B15_P07", "B15_P08", "B15_P09", "B16_P01",
            "B16_P02", "B16_P03", "B16_P04", "B16_P05", "B16_P06", "B16_P07", "B16_P08", "B16_P09",
            "B17_P01", "B17_P02", "B17_P03", "B17_P04", "B17_P05", "B17_P06", "B17_P07", "B17_P08",
            "B17_P09", "B18_P01", "B18_P02", "B18_P03", "B18_P04", "B18_P05", "B18_P06", "B18_P07",
            "B18_P08", "B18_P09", "B19_P01", "B19_P02", "B19_P03", "B19_P04", "B19_P05", "B19_P06",
            "B19_P07", "B19_P08", "B19_P09", "B20_P01", "B20_P02", "B20_P03", "B20_P04", "B20_P05",
            "B20_P06", "B20_P07", "B20_P08", "B20_P09", "B21_P01", "B21_P02", "B21_P03", "B21_P04",
            "B21_P05", "B21_P06", "B21_P07", "B21_P08", "B21_P09", "B22_P01", "B22_P02", "B22_P03",
            "B22_P04", "B22_P05", "B22_P06", "B22_P07", "B22_P08", "B22_P09", "B23_P01", "B23_P02",
            "B23_P03", "B23_P04", "B23_P05", "B23_P06", "B23_P07", "B23_P08", "B23_P09", "B24_P01",
            "B24_P02", "B24_P03", "B24_P04", "B24_P05", "B24_P06", "B24_P07", "B24_P08", "B24_P09",
            "B25_P01", "B25_P02", "B25_P03", "B25_P04", "B25_P05", "B25_P06", "B25_P07", "B25_P08",
            "B25_P09", "B26_P01", "B26_P02", "B26_P03", "B26_P04", "B26_P05", "B26_P06", "B26_P07",
            "B26_P08", "B26_P09", "B27_P01", "B27_P02", "B27_P03", "B27_P04", "B27_P05", "B27_P06",
            "B27_P07", "B27_P08", "B27_P09", "B28_P01", "B28_P02", "B28_P03", "B28_P04", "B28_P05",
            "B28_P06", "B28_P07", "B28_P08", "B28_P09", "S01_P01", "S01_P02", "S01_P03", "S01_P04",
            "S01_P05", "S01_P06", "S01_P07", "S01_P08", "S01_P09", "S02_P01", "S02_P02", "S02_P03",
            "S02_P04", "S02_P05", "S02_P06", "S02_P07", "S02_P08", "S02_P09", "S03_P01", "S03_P02",
            "S03_P03", "S03_P04", "S03_P05", "S03_P06", "S03_P07", "S03_P08", "S03_P09", "S04_P01",
            "S04_P02", "S04_P03", "S04_P04", "S04_P05", "S04_P06", "S04_P07", "S04_P08", "S04_P09",
            "S05_P01", "S05_P02", "S05_P03", "S05_P04", "S05_P05", "S05_P06", "S05_P07", "S05_P08",
            "S05_P09", "S06_P01", "S06_P02", "S06_P03", "S06_P04", "S06_P05", "S06_P06", "S06_P07",
            "S06_P08", "S06_P09", "S07_P01", "S07_P02", "S07_P03", "S07_P04", "S07_P05", "S07_P06",
            "S07_P07", "S07_P08", "S07_P09", "S08_P01", "S08_P02", "S08_P03", "S08_P04", "S08_P05",
            "S08_P06", "S08_P07", "S08_P08", "S08_P09", "W01_P01", "W01_P02", "W01_P03", "W01_P04",
            "W01_P05", "W01_P06", "W01_P07", "W01_P08", "W01_P09", "W02_P01", "W02_P02", "W02_P03",
            "W02_P04", "W02_P05", "W02_P06", "W02_P07", "W02_P08", "W02_P09", "W03_P01", "W03_P02",
            "W03_P03", "W03_P04", "W03_P05", "W03_P06", "W03_P07", "W03_P08", "W03_P09", "W04_P01",
            "W04_P02", "W04_P03", "W04_P04", "W04_P05", "W04_P06", "W04_P07", "W04_P08", "W04_P09",
            "W05_P01", "W05_P02", "W05_P03", "W05_P04", "W05_P05", "W05_P06", "W05_P07", "W05_P08",
            "W05_P09", "W06_P01", "W06_P02", "W06_P03", "W06_P04", "W06_P05", "W06_P06", "W06_P07",
            "W06_P08", "W06_P09", "W07_P01", "W07_P02", "W07_P03", "W07_P04", "W07_P05", "W07_P06",
            "W07_P07", "W07_P08", "W07_P09", "W08_P01", "W08_P02", "W08_P03", "W08_P04", "W08_P05",
            "W08_P06", "W08_P07", "W08_P08", "W08_P09", "W10_P01", "W10_P02", "W10_P03", "W10_P04",
            "W10_P05", "W10_P06", "W10_P07", "W10_P08", "W10_P09", "W11_P01", "W11_P02", "W11_P03",
            "W11_P04", "W11_P05", "W11_P06", "W11_P07", "W11_P08", "W11_P09", "W12_P01", "W12_P02",
            "W12_P03", "W12_P04", "W12_P05", "W12_P06", "W12_P07", "W12_P08", "W12_P09", "W13_P01",
            "W13_P02", "W13_P03", "W13_P04", "W13_P05", "W13_P06", "W13_P07", "W13_P08", "W13_P09",
            "W15_P01", "W15_P02", "W15_P03", "W15_P04", "W15_P05", "W15_P06", "W15_P07", "W15_P08",
            "W15_P09", "W16_P01", "W16_P02", "W16_P03", "W16_P04", "W16_P05", "W16_P06", "W16_P07",
            "W16_P08", "W16_P09", "W17_P01", "W17_P02", "W17_P03", "W17_P04", "W17_P05", "W17_P06",
            "W17_P07", "W17_P08", "W17_P09", "W18_P01", "W18_P02", "W18_P03", "W18_P04", "W18_P05",
            "W18_P06", "W18_P07", "W18_P08", "W18_P09", "W19_P01", "W19_P02", "W19_P03", "W19_P04",
            "W19_P05", "W19_P06", "W19_P07", "W19_P08", "W19_P09", "W20_P01", "W20_P02", "W20_P03",
            "W20_P04", "W20_P05", "W20_P06", "W20_P07", "W20_P08", "W20_P09", "W21_P01", "W21_P02",
            "W21_P03", "W21_P04", "W21_P05", "W21_P06", "W21_P07", "W21_P08", "W21_P09", "W22_P01",
            "W22_P02", "W22_P03", "W22_P04", "W22_P05", "W22_P06", "W22_P07", "W22_P08", "W22_P09",
        };

        /// <summary>
        /// 判据单源：该被动 skill_id 是否属于池侧退役集合。Trim + Ordinal（与 <see cref="IsRetiredWuhun"/> /
        /// <see cref="IsExempt"/> 同款，**不做大小写不敏感**）；null/空恒 false。
        /// 唯一宿主消费点 = <c>SkillSystem.EnsureLoaded</c> 的 Pool 装配循环（仅此一处）。
        /// <para><b>为何用只读 HashSet</b>：清单 9 项时线性扫无感，504 项后宿主每装一次池要对每条目录定义
        /// （1010 条内置 + 504 行 CSV 被动）各扫一遍 = 约 76 万次字符串比较。集合在静态构造期建好、
        /// 之后只读（不引入静态可变状态）；判据语义一字未变（Trim + Ordinal，不做大小写不敏感）。</para>
        /// </summary>
        public static bool IsRetiredPassiveSkill(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            string id = skillId.Trim();
            if (id.Length == 0) return false;
            return RetiredPassiveSkillIdSet.Contains(id);
        }

        /// <summary>清单的查找形态（与 <see cref="RetiredPassiveSkillIds"/> 同源，声明顺序在其后 ⇒ 静态初始化有保证）。</summary>
        private static readonly HashSet<string> RetiredPassiveSkillIdSet =
            new HashSet<string>(RetiredPassiveSkillIds, StringComparer.Ordinal);

        /// <summary>
        /// 纯函数：滤掉池侧退役的被动行，返回**新表**（不改入参）。与 <see cref="FilterRetired"/> 同款契约：
        /// null/空不抛（返回空表 + removed=0）、幂等（再滤一次 removed=0）、不重排/不洗字段。
        /// <para><b>今日无宿主调用点</b>（池侧过滤在 <c>SkillSystem</c> 的 Catalog 循环里按 skill_id 判，逐行形态不同），
        /// 它是 504 批（已落地：清单 9 → CSV 全量 504 行）与单元测试的执行面：判据单源不能只有谓词，
        /// 否则「按表过滤」的语义无处可测。</para>
        /// </summary>
        public static List<PassiveSkillRowV2> FilterRetiredPassiveRows(IReadOnlyList<PassiveSkillRowV2> rows, out int removed)
        {
            removed = 0;
            var kept = new List<PassiveSkillRowV2>();
            if (rows == null) return kept;
            for (int i = 0; i < rows.Count; i++)
            {
                PassiveSkillRowV2 row = rows[i];
                if (row != null && IsRetiredPassiveSkill(row.SkillId))
                {
                    removed++;
                    continue;
                }
                kept.Add(row);
            }
            return kept;
        }
    }
}
