using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-11 增益/减益语义层 xUnit：叠加三规则 / 免疫窗口 / 驱散标签 / DoT 首跳延迟 /
    /// 状态反应表 G19（原版白名单 + 每目标每技能 ICD）/ 标记层数阈值引爆 G23。
    /// 末尾一组为基线零变化断言（505 行 + W01_A02/W02_A09 两引导技）。
    /// </summary>
    public sealed class BuffSemanticsRulesTests
    {
        private const string ActiveFile = "active_skill_defs.csv";

        // ============================================================================================
        // 1. 缺省契约：全部语义键缺省 = 旧行为（R3a2 后只剩 mark）
        // ============================================================================================

        [Fact]
        public void Parse_EmptyMap_IsDefault()
        {
            PayloadSemantics sem;
            string error;
            Assert.True(PayloadSemantics.TryParse(SkillParamMap.Empty, out sem, out error), error);
            Assert.True(sem.IsDefault);
            Assert.Equal(0, sem.MaxStacks);
            Assert.Null(sem.Mark);

            Assert.True(PayloadSemantics.TryParse(null, out sem, out error));
            Assert.True(sem.IsDefault);
        }

        [Fact]
        public void Parse_NonSemanticKeysOnly_IsDefault()
        {
            var map = Map("stat=damage_pct", "value=12", "duration=6", "max_stacks=1");
            PayloadSemantics sem;
            string error;
            Assert.True(PayloadSemantics.TryParse(map, out sem, out error), error);
            // max_stacks=1 是旧口径的合法写法，语义层只把它们当数值读，不算「新键」
            Assert.Null(sem.Mark);
            Assert.Equal(1, sem.MaxStacks);
        }

        // ============================================================================================
        // 2. stack_mode 三规则 + max_stacks
        // ============================================================================================

        [Fact]
        public void Parse_MaxStacks_ClampedToThresholdCap()
        {
            PayloadSemantics sem;
            string error;
            Assert.True(PayloadSemantics.TryParse(Map("max_stacks=5"), out sem, out error), error);
            Assert.Equal(5, sem.MaxStacks);

            Assert.True(PayloadSemantics.TryParse(Map("max_stacks=1000"), out sem, out error), error);
            Assert.Equal(MarkRules.MaxThreshold, sem.MaxStacks);
        }

        [Fact]
        public void Parse_MaxStacks_NonNumeric_ReturnsError()
        {
            PayloadSemantics sem;
            string error;
            Assert.False(PayloadSemantics.TryParse(Map("max_stacks=lots"), out sem, out error));
            Assert.Contains("max_stacks", error);
        }

        // ============================================================================================
        // 3. 叠加三规则的运行时换算
        // ============================================================================================

        // ============================================================================================
        // 4. 免疫窗口（D15：时间或次数先到期 + 重施刷新）
        // ============================================================================================

        // ============================================================================================
        // 5. 驱散标签
        // ============================================================================================

        // ============================================================================================
        // 6. DoT 首跳延迟
        // ============================================================================================

        // ============================================================================================
        // 7. 状态反应表 G19
        // ============================================================================================

        // ============================================================================================
        // 8. 标记层数 + 阈值引爆 G23
        // ============================================================================================

        [Fact]
        public void Mark_AccumulatesAndDetonatesAtThreshold()
        {
            int stacks;
            bool detonate;

            Assert.True(MarkRules.TryAccumulate(0, 1, 3, out stacks, out detonate));
            Assert.Equal(1, stacks);
            Assert.False(detonate);

            Assert.True(MarkRules.TryAccumulate(1, 1, 3, out stacks, out detonate));
            Assert.Equal(2, stacks);
            Assert.False(detonate);

            Assert.True(MarkRules.TryAccumulate(2, 1, 3, out stacks, out detonate));
            Assert.Equal(0, stacks); // 引爆后清零
            Assert.True(detonate);
        }

        [Fact]
        public void Mark_MultiStackHitOverflowsCleanly()
        {
            int stacks;
            bool detonate;
            Assert.True(MarkRules.TryAccumulate(1, 3, 3, out stacks, out detonate));
            Assert.True(detonate);
            Assert.Equal(1, stacks); // 超出阈值的部分保留
        }

        [Fact]
        public void Mark_NoThreshold_NeverDetonates()
        {
            int stacks;
            bool detonate;
            Assert.True(MarkRules.TryAccumulate(50, 5, 0, out stacks, out detonate));
            Assert.False(detonate);
            Assert.Equal(55, stacks); // 只累积

            Assert.True(MarkRules.TryAccumulate(MarkRules.MaxThreshold, 10, 0, out stacks, out detonate));
            Assert.False(detonate);
            Assert.Equal(MarkRules.MaxThreshold, stacks); // 封顶
        }

        [Fact]
        public void Parse_Mark_NameThresholdAndDefaults()
        {
            PayloadSemantics sem;
            string error;
            // 阈值复用 max_stacks（payload 取值语法不允许 `名字:阈值` 子参数）
            Assert.True(PayloadSemantics.TryParse(Map("mark=leiyin", "max_stacks=3", "value=40"), out sem, out error), error);
            Assert.NotNull(sem.Mark);
            Assert.Equal("leiyin", sem.Mark.Name);
            Assert.Equal(3, sem.Mark.Threshold);
            Assert.Equal(40f, sem.Mark.BlastFlat);
            Assert.Equal(1, sem.Mark.StacksPerHit);

            Assert.True(PayloadSemantics.TryParse(Map("mark=leiyin", "max_stacks=4", "amount=2"), out sem, out error), error);
            Assert.Equal(4, sem.Mark.Threshold);
            Assert.Equal(2, sem.Mark.StacksPerHit);

            // 只累积不引爆（无 max_stacks/阈值）
            Assert.True(PayloadSemantics.TryParse(Map("mark=leiyin"), out sem, out error), error);
            Assert.Equal(0, sem.Mark.Threshold);
        }

        // ============================================================================================
        // M8-R4-d/C16：引爆双义拆——新键 mark_blast_flat / mark_blast_scale 显式优先，旧 value/scale 兼容
        // ============================================================================================

        [Fact]
        public void Parse_Mark_BlastDedicatedKeys_WinOverLegacyAliases()
        {
            PayloadSemantics sem;
            string error;

            // 旧写法零变化：只写 value 时，引爆固伤仍 = value（拆分前逐字节同值）
            Assert.True(PayloadSemantics.TryParse(Map("mark=leiyin", "max_stacks=3", "value=40"), out sem, out error), error);
            Assert.Equal(40f, sem.Mark.BlastFlat);
            Assert.Equal(0f, sem.Mark.BlastScale);

            // 新键显式优先：value 仍是减益幅度（语义层不抹它，消费端自己读 p.Value），引爆固伤看新键
            Assert.True(PayloadSemantics.TryParse(
                Map("mark=leiyin", "max_stacks=3", "value=40", "mark_blast_flat=7"), out sem, out error), error);
            Assert.Equal(7f, sem.Mark.BlastFlat);

            // 倍率侧同理：旧 scale 兼容、新键优先
            Assert.True(PayloadSemantics.TryParse(Map("mark=leiyin", "max_stacks=3", "scale=1.5"), out sem, out error), error);
            Assert.Equal(1.5f, sem.Mark.BlastScale);
            Assert.True(PayloadSemantics.TryParse(
                Map("mark=leiyin", "max_stacks=3", "scale=1.5", "mark_blast_scale=2.5"), out sem, out error), error);
            Assert.Equal(2.5f, sem.Mark.BlastScale);

            // 显式 0 = 关掉引爆（不再回落到旧 value），负值按 0（与旧 Math.Max(0f,…) 同口径）
            Assert.True(PayloadSemantics.TryParse(
                Map("mark=leiyin", "max_stacks=3", "value=40", "mark_blast_flat=0"), out sem, out error), error);
            Assert.Equal(0f, sem.Mark.BlastFlat);
            Assert.True(PayloadSemantics.TryParse(
                Map("mark=leiyin", "max_stacks=3", "mark_blast_flat=-5"), out sem, out error), error);
            Assert.Equal(0f, sem.Mark.BlastFlat);

            // 无 mark 时新键不改变任何语义（不会凭空弄出一个标记）
            Assert.True(PayloadSemantics.TryParse(Map("mark_blast_flat=7"), out sem, out error), error);
            Assert.Null(sem.Mark);
        }

        // ============================================================================================
        // M8-R4-d/C33：光环 include_self 纯规则（缺省 1 = 含自身 = 旧行为；多行 0 优先）
        // ============================================================================================

        [Fact]
        public void AuraIncludeSelf_DefaultIncludesCaster()
        {
            Assert.True(AuraPulseRules.ResolveIncludeSelf(null));
            Assert.True(AuraPulseRules.ResolveIncludeSelf(new[] { -1f, -1f }));
            Assert.True(AuraPulseRules.ResolveIncludeSelf(new[] { 1f, 1f }));
            Assert.True(AuraPulseRules.ResolveIncludeSelf(new[] { float.NaN, 1f }));
        }

        [Fact]
        public void AuraIncludeSelf_AnyRowZeroExcludesCaster()
        {
            // 自身那一份是「全行合成一整包」，无法逐行排除 ⇒ 任一行写 0 即排除（免得写了却静默无效）
            Assert.False(AuraPulseRules.ResolveIncludeSelf(new[] { 0f }));
            Assert.False(AuraPulseRules.ResolveIncludeSelf(new[] { 1f, 0f }));
            Assert.False(AuraPulseRules.ResolveIncludeSelf(new[] { -1f, 1f, 0f }));
        }

        [Fact]
        public void Parse_Mark_NonIdentifierValuesRejectedByRules()
        {
            // DSL 层（SkillParamSyntax）先挡一道：取值必须是数字或小写标识符。
            // 这里再锁一层规则层的自守：直接构造非法 SkillParamMap 也必须报错而不是静默。
            PayloadSemantics sem;
            string error;
            Assert.False(PayloadSemantics.TryParse(DirectMap("mark", "LeiYin"), out sem, out error));
            Assert.Contains("mark", error);

            // R3a2：cleanse_tag / reaction / stack_mode 三键机制已删 ⇒ 写上去不再有语义
            // （语法白名单也不放行 ⇒ 定义层直接拒红，走的是白名单而不是解析器）。
            Assert.True(PayloadSemantics.TryParse(DirectMap("reaction", "poison"), out sem, out error), error);
            Assert.True(PayloadSemantics.TryParse(DirectMap("stack_mode", "refresh_all"), out sem, out error), error);
        }

        // ============================================================================================
        // 9. 语义键共存/克隆隔离（R3a2 后仅 mark）
        // ============================================================================================

        // ============================================================================================
        // 9b. 光环补参（refine#2 P0-1/P0-3）：脉冲周期 + 远端合并基线
        // ============================================================================================

        [Fact]
        public void AuraPulse_DefaultIsLegacyHalfSecond()
        {
            Assert.Equal(0.5f, AuraPulseRules.DefaultPulseSeconds);
            Assert.Equal(0.5f, AuraPulseRules.ResolvePulsePeriod(null));
            Assert.Equal(0.5f, AuraPulseRules.ResolvePulsePeriod(new float[0]));
            // 全行未声明 duration（0）→ 回退旧硬编码
            Assert.Equal(0.5f, AuraPulseRules.ResolvePulsePeriod(new[] { 0f, 0f }));
        }

        [Fact]
        public void AuraPulse_TakesSmallestPositiveAndClamps()
        {
            // 多 entry 取最小正值（最快节拍为准）
            Assert.Equal(1f, AuraPulseRules.ResolvePulsePeriod(new[] { 2f, 1f, 3f }));
            // 低于下限钳到 0.2
            Assert.Equal(AuraPulseRules.MinPulseSeconds, AuraPulseRules.ResolvePulsePeriod(new[] { 0.05f }));
            Assert.Equal(0.2f, AuraPulseRules.MinPulseSeconds);
            // 高于上限钳到 5
            Assert.Equal(AuraPulseRules.MaxPulseSeconds, AuraPulseRules.ResolvePulsePeriod(new[] { 12f }));
            Assert.Equal(5f, AuraPulseRules.MaxPulseSeconds);
            // 负值/NaN/Infinity 视为未声明
            Assert.Equal(0.5f, AuraPulseRules.ResolvePulsePeriod(new[] { -1f, float.NaN, float.PositiveInfinity }));
            Assert.Equal(2f, AuraPulseRules.ResolvePulsePeriod(new[] { -1f, 0f, 2f }));
        }

        [Fact]
        public void AuraPulse_RemoteMergeDefaultsToOverwrite()
        {
            // 缺省（takeStrongest=false）= 旧「删前缀 + 覆盖写」→ 取本次值，联机基线零变化
            Assert.Equal(3f, AuraPulseRules.MergeRemoteValue(10f, 3f, false));
            Assert.Equal(10f, AuraPulseRules.MergeRemoteValue(10f, 3f, true)); // 显式开启才取最强
            Assert.Equal(7f, AuraPulseRules.MergeRemoteValue(3f, 7f, true));
            Assert.Equal(7f, AuraPulseRules.MergeRemoteValue(3f, 7f, false));
            Assert.Equal(0f, AuraPulseRules.MergeRemoteValue(0f, 0f, false));
        }

        // ============================================================================================
        // 9c. 标记过期（refine#2 P0-2）：过期清零后重新累积
        // ============================================================================================

        [Fact]
        public void Mark_ExpiryCheck_RunsBeforeTtlRefresh()
        {
            Assert.False(MarkRules.IsExpired(0f, 100f));      // 未建立存活期
            Assert.False(MarkRules.IsExpired(105f, 100f));   // 未过期
            Assert.True(MarkRules.IsExpired(100f, 100f));    // 到点即过期
            Assert.True(MarkRules.IsExpired(99f, 100f));

            // 过期 → 清零重累积：2 层放 3 秒后过期，再累 1 层应从 1 起算而不是 3
            int stacks = 2;
            if (MarkRules.IsExpired(3f, 5f)) stacks = 0;
            int newStacks;
            bool detonate;
            MarkRules.TryAccumulate(stacks, 1, 3, out newStacks, out detonate);
            Assert.Equal(1, newStacks);
            Assert.False(detonate);
        }

        // ============================================================================================
        // 9d. 反应合成底钳（refine#2 P1-4）：只为增幅，不叠加原生抗性削弱
        // ============================================================================================

        // ============================================================================================
        // 10. 基线零变化：505 行全部缺省 + 两引导技照旧编译
        // ============================================================================================

        [Fact]
        public void Baseline_All505Rows_PayloadSemanticsDefault()
        {
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);

            int payloadCount = 0;
            foreach (var row in rows)
            {
                foreach (var spec in row.Payloads)
                {
                    payloadCount++;
                    PayloadSemantics sem;
                    string error;
                    Assert.True(PayloadSemantics.TryParse(spec.Params, out sem, out error), row.SkillId + ": " + error);
                    Assert.True(sem.IsDefault, row.SkillId + " 的 payload 语义应为缺省态（旧行为零变化）");
                }
            }
            Assert.True(payloadCount >= 505, "payload 总数异常：" + payloadCount);
        }

        [Fact]
        public void Baseline_GuideChannelSkills_StillCompile()
        {
            var byId = IndexById(LoadActiveRows());
            foreach (string id in new[] { "W01_A02", "W02_A09" })
            {
                Assert.True(byId.ContainsKey(id), "主动表缺少 " + id);
                SkillPrimitivePlan plan;
                string error;
                Assert.True(SkillPrimitivePlan.TryCompile(byId[id], out plan, out error), id + " 编译失败：" + error);
                Assert.Equal(SkillDelivery.ChannelHold, plan.Delivery.Kind);
            }
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillParamMap Map(params string[] pairs)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            string raw = string.Join(";", pairs);
            SkillParamMap map;
            string error;
            Assert.True(SkillParamSyntax.TryParseParamMap(raw, out map, out error), error);
            Assert.NotNull(dict);
            return map;
        }

        /// <summary>绕过 DSL 语法层直接造 map（只用于锁规则层的自守/降级行为）。</summary>
        private static SkillParamMap DirectMap(string key, string value)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            dict[key] = value;
            return SkillParamMap.FromDictionary(dict, key + "=" + value);
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(ReadDataText(ActiveFile), ActiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static Dictionary<string, ActiveSkillRowV2> IndexById(List<ActiveSkillRowV2> rows)
        {
            var byId = new Dictionary<string, ActiveSkillRowV2>(StringComparer.Ordinal);
            foreach (var row in rows) byId[row.SkillId] = row;
            return byId;
        }

        private static string ReadDataText(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
