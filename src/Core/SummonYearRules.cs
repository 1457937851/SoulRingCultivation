using System;

namespace DouluoDalu
{
    // 召唤物年份政策（怪物年份体系二期 issue 02，拍板②「召唤物精细化」）：纯规则零 Unity 依赖
    //
    // 现状事实（issue 02 §1 已逐条核实）：真正会吃到年份的只有三类 Character——
    //   a) 驯养动物：野生 Awake 时就掷好年份写进 ZDO，驯服不会清键 ⇒ 驯服后**保留**野生年份与词缀；
    //   b) dd_spawndummy 调试靶怪：原版 Greyling 走正常 Instantiate → Character.Awake 补丁 → 掷年份，
    //      于是靶怪被乘了 HpMult（面板血量≠指定 hp）、精英放大 1.15、头顶显示年份、击杀还掉环掉骨；
    //   c) 原版刷怪 / Boss 召唤小怪：视为野生，合理，不动。
    // Mod 幻影（`dd_summon_phantom`）与骨墙都不是 Character，Character.Awake 补丁根本不触发 ⇒ 天然免疫；
    // 武魂真身是本地玩家 Character，靠 EnsureInfo 的 `c is Player` 排除天然免疫。
    //
    // 本文件只提供判据，宿主（MonsterYear.PurgeYearForDebugDummy / ConsoleCommands.DdSpawnDummy）只做接线：
    // 年份在 Instantiate 内 Awake 就掷好了，宿主**只能生成后**净化——这是本波唯一的行为改动，
    // 其余两类（驯养 / 原版召唤小兵）零行为改动，只用政策表 + 源码锁 + 文档钉成「既定特性」。
    //
    // 零新 ZDO 键、零新 RPC、零 cfg 键：净化只把既有三键写成「未掷」现值域（dd_year=0），不构成换包边界。

    /// <summary>年份来源分类（政策表键）：谁能吃年份、谁必须净化、谁天然免疫。</summary>
    public enum EntityYearSource
    {
        /// <summary>野生怪（含原版刷怪）：正常掷年份，保留。</summary>
        WildMonster = 0,

        /// <summary>驯养动物：保留野生时已掷的年份与词缀 = <b>既定特性</b>（驯服不改强度，零行为改动）。</summary>
        TamedAnimal = 1,

        /// <summary>调试靶怪 dd_spawndummy：唯一必须净化的来源（否则变成刷环机 + 血量污染）。</summary>
        DebugDummy = 2,

        /// <summary>Mod 幻影 dd_summon_phantom：非 Character，天然免疫（真 Character 化是远期预案，本波不实现）。</summary>
        ModPhantom = 3,

        /// <summary>原版 Boss/事件的召唤小怪：视为野生，保留（拍板②，不加豁免）。</summary>
        VanillaSummonedMinion = 4,
    }

    public static class SummonYearRules
    {
        /// <summary>
        /// 精英体型缩放单源（宿主 MonsterYear.EnsureInfo 的 Scaled 块消费它）。
        /// **2026-12-03 尘拍板：保留 ×1.15**（设计文档原写 ×1.2 作废；原「尚未拍板/现状跟随值」措辞已销账）。
        /// 参数契约 §8.5「怪物年份二期波 A 记债」① 已销账，此处为定值，不再作待定项：
        ///   - 禁改成 1.2（拍板已定为 1.15）；
        ///   - 测试期望仍一律引用本常量（不把 1.15 抄成字面量），将来若有新拍板只改这一处。
        /// 历史注记：本常量曾作为「实现跟随值」存在，注释写「尘若拍板 1.2 只需改这一处」。
        /// </summary>
        public const float EliteScale = 1.15f;

        /// <summary>
        /// 年份三键（与 MonsterYear.EnsureInfo 的 ZDO 写回同一组）：净化时清零、测试做跨文件一致性锁。
        /// 零第四键 = 本波不是换包边界（dd_year=0 属「未掷」现值域）。
        /// </summary>
        public static readonly string[] YearZdoKeys = { "dd_year", "dd_elite", "dd_affix" };

        /// <summary>Mod 幻影的 GameObject 名（与 BossMechanicRuntime 两处 new GameObject 字面量一致，防远期预案漂移）。</summary>
        public const string PhantomGameObjectName = "dd_summon_phantom";

        /// <summary>
        /// 政策表：是否需要净化年份。<b>只有调试靶怪</b>——
        /// 野生/原版召唤小兵保留是合理的，驯养保留是既定特性，幻影天然免疫（政策位预留给远期真 Character 化）。
        /// </summary>
        public static bool ShouldPurgeYear(EntityYearSource source)
        {
            return source == EntityYearSource.DebugDummy;
        }

        /// <summary>
        /// 净化后的恢复因子（把 Awake 期间已应用的乘算除回去）：
        ///   scaleDiv —— 体型：年份体型（<paramref name="yearScale"/>，线性至年份体型上限）与精英体型
        ///               （<see cref="EliteScale"/>）取大不叠乘，单源 <see cref="MonsterScalingRules.CombineBodyScale"/>；
        ///               宿主做 localScale /= scaleDiv；
        ///   speedDiv —— 词缀移速：<b>单源</b>复用 <see cref="Affix.SpeedMultiplier"/>（迅捷 ×1.2 / 沉重 ×0.85，
        ///               严禁在宿主另抄一份系数表），无速度词缀时 = 1（宿主做 m_speed /= speedDiv）。
        /// 除数为 0/NaN 时一律回落 1，杜绝把 m_speed 除成 0/NaN 的死靶。
        /// </summary>
        public static void ComputePurgeRestore(bool elite, float yearScale, string affixCsv, out float scaleDiv, out float speedDiv)
        {
            scaleDiv = SanitizeDivisor(MonsterScalingRules.CombineBodyScale(yearScale, elite, EliteScale));
            speedDiv = SanitizeDivisor(Affix.SpeedMultiplier(affixCsv ?? ""));
        }

        /// <summary>
        /// 除数洗白（纯函数，单独暴露以便可证）：0 / 负数 / NaN 一律回落 1，
        /// 杜绝 m_speed /= 0 或 /= NaN（除成 0 或 NaN 的死靶/死分身）。
        ///
        /// 可证性：唯一入参源是 <see cref="Affix.SpeedMultiplier"/>，它从 1f 起只乘 1.2f / 0.85f，
        /// 而 csv 解析侧 <see cref="Affix.FromCsv"/> 会去重（同 id 不重复累乘）⇒ 值域恒在 [0.85, 1.2]，
        /// 即本兜底在现有数据下**不可达**，属防御而非主路径。
        /// 注意：±Inf 不在洗白范围（当前值域不可能产生）；若未来引入 Inf 通道，必须先拍板口径再改本函数。
        /// 交叉引用（合入后找茬 C2）：同族 <see cref="RingContainerRules.SanitizeDropRate"/>（CoopLootStateMachine.cs）对 ±Inf **回落默认**——掉率可被服主经 cfg 直写非有限值，必须洗白；本函数入参源值域恒正无 Inf 通道，故 ±Inf 直通。两函数口径差异是刻意的，不是不一致 bug。
        /// </summary>
        public static float SanitizeDivisor(float div)
        {
            if (float.IsNaN(div) || div <= 0f) return 1f;
            return div;
        }

        /// <summary>
        /// 墓碑判据：组件在场且 Init=true ⇒ EnsureInfo 立即返回既有 info（永不重掷年份）。
        /// 镜像宿主 src/MonsterYear.cs 的 `if (info != null && info.Init) return info;` 早退——
        /// 净化的墓碑（Year=0 / Init=true）虽仍会触发 RewardKill 的 `info == null || info.Year &lt;= 0`
        /// 兜底<b>调用</b>，但被这条早退原样挡住，不会重掷。真摘组件才会失守（兜底重掷 → 刷环）。
        /// </summary>
        public static bool EnsureInfoSkipsReroll(bool infoPresent, bool init)
        {
            return infoPresent && init;
        }

        /// <summary>是否 Mod 幻影（Ordinal 全等；大小写不同不算，防同名族误命中）。</summary>
        public static bool IsModPhantomName(string gameObjectName)
        {
            return string.Equals(gameObjectName, PhantomGameObjectName, StringComparison.Ordinal);
        }
    }
}
