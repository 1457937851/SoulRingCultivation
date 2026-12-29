using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4c-2（Q16 / C11 / 待办#15）：**cleanse 三分类 + 清踉跄**。
    ///
    /// <para>分类判据的单源是 Core 的 <see cref="SkillCleanseTaxonomy"/>（13 条目），宿主 `DdBuffs.SkillCleanse`
    /// 只保留「怎么移除」的机械动作 + 清踉跄反射。本文件锁四件事：</para>
    /// <list type="number">
    /// <item>分类表本身（control 跨 custom/vanilla 两维 = C11 的核心裁决；dot 只收伤害）；</item>
    /// <item>旧三档（all/custom/vanilla）逐项等价 —— 换到新表驱动不得改变既有行为；</item>
    /// <item>枚举/wire 追加稳定（旧整数 0/1/2 与旧词逐字节不变，越界值仍被丢弃）；</item>
    /// <item>清踉跄：字段候选、只 all/control 生效、取不到降级（日志非哑 catch）、跨端走既有 RPC。</item>
    /// </list>
    /// </summary>
    public sealed class CleanseTaxonomyTests
    {
        // ============================================================================================
        // ① 分类表：一条目一分类（control 跨两维 = C11）
        // ============================================================================================

        [Fact]
        public void Taxonomy_HasThirteenEntries_NineCustomPlusFourVanilla()
        {
            Assert.Equal(13, SkillCleanseTaxonomy.Entries.Count);
            Assert.Equal(9, SkillCleanseTaxonomy.Entries.Count(e => e.Layer == SkillCleanseLayer.Custom));
            Assert.Equal(4, SkillCleanseTaxonomy.Entries.Count(e => e.Layer == SkillCleanseLayer.Vanilla));
            // 键唯一（宿主按 Key 分派，重复键 = 一条动作吃掉另一条）
            Assert.Equal(SkillCleanseTaxonomy.Entries.Count,
                SkillCleanseTaxonomy.Entries.Select(e => e.Key).Distinct(StringComparer.Ordinal).Count());
        }

        [Theory]
        [InlineData(SkillCleanseTaxonomy.KeySlowSe, SkillCleanseCategory.Control)]
        [InlineData(SkillCleanseTaxonomy.KeyAttackSlow, SkillCleanseCategory.Control)]
        [InlineData(SkillCleanseTaxonomy.KeyStun, SkillCleanseCategory.Control)]
        [InlineData(SkillCleanseTaxonomy.KeyTaunt, SkillCleanseCategory.Control)]
        [InlineData(SkillCleanseTaxonomy.KeyRoot, SkillCleanseCategory.Control)]
        [InlineData(SkillCleanseTaxonomy.KeyVanillaFrost, SkillCleanseCategory.Control)]
        [InlineData(SkillCleanseTaxonomy.KeyVanillaTared, SkillCleanseCategory.Control)]
        [InlineData(SkillCleanseTaxonomy.KeySkillDot, SkillCleanseCategory.Dot)]
        [InlineData(SkillCleanseTaxonomy.KeyVanillaPoison, SkillCleanseCategory.Dot)]
        [InlineData(SkillCleanseTaxonomy.KeyVanillaBurning, SkillCleanseCategory.Dot)]
        [InlineData(SkillCleanseTaxonomy.KeyVulnerable, SkillCleanseCategory.Vulnerability)]
        [InlineData(SkillCleanseTaxonomy.KeySwordField, SkillCleanseCategory.Vulnerability)]
        [InlineData(SkillCleanseTaxonomy.KeyDebuffSePrefix, SkillCleanseCategory.Vulnerability)]
        public void Taxonomy_EachEntryHasItsRuledCategory(string key, SkillCleanseCategory expected)
        {
            SkillCleanseEntry entry = SkillCleanseTaxonomy.Entries.Single(e => e.Key == key);
            Assert.Equal(expected, entry.Category);
        }

        [Fact]
        public void Control_CrossesCustomAndVanilla_WhichIsWhyTheOldSplitCouldNotExpressIt()
        {
            // C11 的核心：control 档必须同时收到「原版冰/焦油」与「自定义眩晕/定身/减速…」——
            // 旧的 doCustom/doVanilla 二分（谁产生的）在结构上做不到这件事。
            var control = SkillCleanseTaxonomy.Entries
                .Where(e => SkillCleanseTaxonomy.Includes(SkillCleanseScope.Control, e)).ToList();
            Assert.Contains(control, e => e.Layer == SkillCleanseLayer.Custom);
            Assert.Contains(control, e => e.Layer == SkillCleanseLayer.Vanilla);
            // 冰/焦油（原版）属控制；毒/燃烧（原版）属伤害 —— 同一层的原版异常被劈成两档
            Assert.Contains(control, e => e.Key == SkillCleanseTaxonomy.KeyVanillaFrost);
            Assert.Contains(control, e => e.Key == SkillCleanseTaxonomy.KeyVanillaTared);
            Assert.DoesNotContain(control, e => e.Key == SkillCleanseTaxonomy.KeyVanillaPoison);
            Assert.DoesNotContain(control, e => e.Key == SkillCleanseTaxonomy.KeyVanillaBurning);
        }

        [Fact]
        public void Dot_IsDamageOnly_AndControlDoesNotIncludeIt()
        {
            var dot = SkillCleanseTaxonomy.Entries
                .Where(e => SkillCleanseTaxonomy.Includes(SkillCleanseScope.Dot, e)).Select(e => e.Key).ToList();
            Assert.Equal(3, dot.Count);
            Assert.Contains(SkillCleanseTaxonomy.KeySkillDot, dot);
            Assert.Contains(SkillCleanseTaxonomy.KeyVanillaPoison, dot);
            Assert.Contains(SkillCleanseTaxonomy.KeyVanillaBurning, dot);
            // 互斥性：控制档不得夹带伤害档（否则「只清控制」会顺手烧掉对方的毒）
            Assert.DoesNotContain(SkillCleanseTaxonomy.KeyVanillaPoison,
                SkillCleanseTaxonomy.Entries.Where(e => SkillCleanseTaxonomy.Includes(SkillCleanseScope.Control, e)).Select(e => e.Key));
        }

        [Fact]
        public void VulnerabilityCategory_IsOnlyClearedByAllOrCustom()
        {
            // 易伤 / 飞剑领域 / 通用自定义减益：既不是控制也不是伤害 ⇒ control/dot 都不动它（设计 §16.2「其余负面」）
            foreach (string key in new[]
            {
                SkillCleanseTaxonomy.KeyVulnerable,
                SkillCleanseTaxonomy.KeySwordField,
                SkillCleanseTaxonomy.KeyDebuffSePrefix
            })
            {
                SkillCleanseEntry e = SkillCleanseTaxonomy.Entries.Single(x => x.Key == key);
                Assert.True(SkillCleanseTaxonomy.Includes(SkillCleanseScope.All, e));
                Assert.True(SkillCleanseTaxonomy.Includes(SkillCleanseScope.Custom, e));
                Assert.False(SkillCleanseTaxonomy.Includes(SkillCleanseScope.Vanilla, e));
                Assert.False(SkillCleanseTaxonomy.Includes(SkillCleanseScope.Control, e));
                Assert.False(SkillCleanseTaxonomy.Includes(SkillCleanseScope.Dot, e));
            }
        }

        // ============================================================================================
        // ② 旧三档逐项等价（改表驱动不得改变既有行为）
        // ============================================================================================

        [Fact]
        public void All_ClearsEverything_CustomAndVanilla_PartitionTheTable()
        {
            Assert.All(SkillCleanseTaxonomy.Entries, e => Assert.True(SkillCleanseTaxonomy.Includes(SkillCleanseScope.All, e)));

            var custom = SkillCleanseTaxonomy.Entries.Where(e => SkillCleanseTaxonomy.Includes(SkillCleanseScope.Custom, e)).ToList();
            var vanilla = SkillCleanseTaxonomy.Entries.Where(e => SkillCleanseTaxonomy.Includes(SkillCleanseScope.Vanilla, e)).ToList();
            Assert.Equal(9, custom.Count);
            Assert.Equal(4, vanilla.Count);
            // 二分不重叠、并集 = 全表（与改前 doCustom/doVanilla 的 9 + 4 逐项一致）
            Assert.DoesNotContain(custom, c => vanilla.Contains(c));
            Assert.Equal(SkillCleanseTaxonomy.Entries.Count, custom.Count + vanilla.Count);
        }

        [Fact]
        public void Custom_LayerKeepsTheExactLegacyNineItems()
        {
            // 改前 `doCustom` 分支逐项：SE_DdSlow / SE_DdSwordField / SE_DdDebuff* +
            // DdAttackSlow / DdVulnerable / DdEnemyStun / DdEnemyTaunt / DdPrimitiveDot / DdEnemyRoot
            var keys = SkillCleanseTaxonomy.Entries
                .Where(e => SkillCleanseTaxonomy.Includes(SkillCleanseScope.Custom, e)).Select(e => e.Key).ToList();
            Assert.Equal(new[]
            {
                SkillCleanseTaxonomy.KeySlowSe,
                SkillCleanseTaxonomy.KeyAttackSlow,
                SkillCleanseTaxonomy.KeyStun,
                SkillCleanseTaxonomy.KeyTaunt,
                SkillCleanseTaxonomy.KeyRoot,
                SkillCleanseTaxonomy.KeySkillDot,
                SkillCleanseTaxonomy.KeyVulnerable,
                SkillCleanseTaxonomy.KeySwordField,
                SkillCleanseTaxonomy.KeyDebuffSePrefix
            }.OrderBy(k => k, StringComparer.Ordinal), keys.OrderBy(k => k, StringComparer.Ordinal));
        }

        // ============================================================================================
        // ③ 枚举 / wire 追加稳定（换包边界）
        // ============================================================================================

        [Fact]
        public void ScopeIntegers_AreAppendOnly()
        {
            Assert.Equal(0, (int)SkillCleanseScope.All);
            Assert.Equal(1, (int)SkillCleanseScope.Custom);
            Assert.Equal(2, (int)SkillCleanseScope.Vanilla);
            Assert.Equal(3, (int)SkillCleanseScope.Control);
            Assert.Equal(4, (int)SkillCleanseScope.Dot);

            // 线上整数往返（跨端 RPC 用的就是它；旧端按 Enum.IsDefined 判越界 ⇒ 3/4 不会误清）
            SkillCleanseScope scope;
            Assert.True(SkillCleanseScopeWire.TryResolve((int)SkillCleanseScope.Control, out scope));
            Assert.Equal(SkillCleanseScope.Control, scope);
            Assert.Equal((int)SkillCleanseScope.Dot, SkillCleanseScopeWire.ToRaw(SkillCleanseScope.Dot));
            Assert.False(SkillCleanseScopeWire.TryResolve(5, out scope));
            Assert.False(SkillCleanseScopeWire.TryResolve(-1, out scope));
        }

        [Fact]
        public void PlanLayer_UnderstandsControlAndDot()
        {
            // 解析 → 计划 → 消费三段同一张词表：写 type=control 必须解析成 Control，而不是回落 All（那会多清）
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(CleanseDef("control"), out plan, out error), error);
            Assert.Equal(SkillCleanseScope.Control, plan.Payloads[0].CleanseScope);
            Assert.True(plan.Payloads[0].HasCleanseScope);

            Assert.True(SkillDefV3Migrator.TryCompile(CleanseDef("dot"), out plan, out error), error);
            Assert.Equal(SkillCleanseScope.Dot, plan.Payloads[0].CleanseScope);

            // 旧三词零变化
            Assert.True(SkillDefV3Migrator.TryCompile(CleanseDef("all"), out plan, out error), error);
            Assert.Equal(SkillCleanseScope.All, plan.Payloads[0].CleanseScope);

            // 词表外仍拒
            Assert.False(SkillDefV3Migrator.TryCompile(CleanseDef("poison"), out plan, out error));
        }

        [Fact]
        public void Labels_AreChinese_ForTheTwoNewScopes()
        {
            Assert.Equal("控制类负面", SkillForgeFieldLabels.CleanseScope(SkillCleanseScope.Control));
            Assert.Equal("持续伤害", SkillForgeFieldLabels.CleanseScope(SkillCleanseScope.Dot));
            // 旧三档一字不动
            Assert.Equal("全部负面状态", SkillForgeFieldLabels.CleanseScope(SkillCleanseScope.All));
            Assert.Equal("魂技负面状态", SkillForgeFieldLabels.CleanseScope(SkillCleanseScope.Custom));
            Assert.Equal("原版异常状态", SkillForgeFieldLabels.CleanseScope(SkillCleanseScope.Vanilla));
        }

        // ============================================================================================
        // ④ 清踉跄：字段候选 / 作用域 / 降级口径
        // ============================================================================================

        [Fact]
        public void StaggerFieldCandidates_AreTheVerifiedPair()
        {
            // 设计写的 m_staggerT 在本版程序集**不存在**（assembly_valheim.dll / Assembly-CSharp.dll 元数据
            // 实读 0 命中）；实读存在的载体是 m_staggerDamage。候选序 = 设计名 → 实读名：
            // 将来游戏把计时器加回来时，第一个候选会自动接上，不需要再改代码。
            Assert.Equal(new[] { "m_staggerT", "m_staggerDamage" }, SkillCleanseTaxonomy.StaggerFieldCandidates.ToArray());
            Assert.Equal("assembly_valheim.dll", SkillCleanseTaxonomy.StaggerFieldVerifiedAssembly);
        }

        [Theory]
        [InlineData(SkillCleanseScope.All, true)]
        [InlineData(SkillCleanseScope.Control, true)]
        [InlineData(SkillCleanseScope.Dot, false)]
        [InlineData(SkillCleanseScope.Custom, false)]
        [InlineData(SkillCleanseScope.Vanilla, false)]
        public void Stagger_OnlyForAllAndControl(SkillCleanseScope scope, bool expected)
        {
            Assert.Equal(expected, SkillCleanseTaxonomy.IncludesStagger(scope));
        }

        [Fact]
        public void HostCleanse_ClearsStaggerThroughTheTaxonomyJudge()
        {
            // 宿主不得自己写「scope == All || scope == Control」（那就是第二份判据）
            string body = SourceLockKit.ExtractMethodBody(ReadSource("src", "DdBuffs.cs"),
                "public static int Apply(Character target, SkillCleanseScope scope, int maxCount = 0, IReadOnlyList<string> tagFilter = null)");
            Assert.Contains("SkillCleanseTaxonomy.IncludesStagger(scope)", body);
            Assert.Contains("ClearStagger(target)", body);
            // 分类表驱动（旧的两档布尔开关不得复活：那是「谁产生的」维度，表达不了控制档）
            Assert.Contains("SkillCleanseTaxonomy.Entries", body);
            Assert.DoesNotContain("bool doCustom", body);
            Assert.DoesNotContain("bool doVanilla", body);
        }

        [Fact]
        public void StaggerReflection_DegradesWithLog_NotSilentCatch_NotThrow()
        {
            string source = ReadSource("src", "DdBuffs.cs");
            string resolve = SourceLockKit.ExtractMethodBody(source,
                "private static System.Reflection.FieldInfo ResolveStaggerField()");
            // 解析失败 ⇒ 警告日志（不是静默返回 null），且**不得扔异常**（禁打断整条净化）
            Assert.Contains("LogWarning", resolve);
            Assert.DoesNotContain("throw ", resolve);
            // 反射取字段必须走 NonPublic（m_staggerDamage 是 private）
            Assert.Contains("NonPublic", resolve);

            string clear = SourceLockKit.ExtractMethodBody(source, "private static bool ClearStagger(Character target)");
            // 写回异常：try/catch + 日志（不是哑 catch）
            Assert.Contains("catch (Exception e)", clear);
            Assert.Contains("LogWarning", clear);
            Assert.DoesNotContain("catch { }", clear);
            Assert.DoesNotContain("catch (Exception) { }", clear);
        }

        // ============================================================================================
        // ⑤ 跨端：scope 整数走既有 RPC，接收端在对方机上按同一张表净化（不另开冗余 RPC）
        // ============================================================================================

        [Fact]
        public void CrossEnd_ReusesTheExistingScopeCarryingRpc()
        {
            string coop = ReadSource("src", "CoopSyncManager.cs");

            // 发送侧：scope 以整数过网（新档 3/4 自动随行）
            string send = SourceLockKit.ExtractMethodBody(coop, "public static void SendCleanseAlly(long peerId, SkillCleanseScope scope, int count, IReadOnlyList<string> tagFilter = null)");
            Assert.Contains("SkillCleanseScopeWire.ToRaw(scope)", send);

            // 接收侧：解析 scope → 调同一条 Apply（清踉跄因此天然过网）
            string recv = SourceLockKit.ExtractMethodBody(coop, "private static void RPC_CleanseAllyEx(long sender, int scopeRaw, int count)");
            Assert.Contains("SkillCleanseScopeWire.TryResolve(scopeRaw, out scope)", recv);
            Assert.Contains("SkillCleanse.Apply(p, scope, count)", recv);

            // 反锁：不得再开一条「只清踉跄」的冗余 RPC（同一件事做两遍，还多一个换包边界）
            Assert.DoesNotContain("DdCleanseAllyStagger", coop);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static SkillDefV3 CleanseDef(string type)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_4C2_CLEANSE",
                WuhunId = "W01",
                Name = "净化",
                School = "辅助",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
            };
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Cleanse };
            payload.Params["type"] = type;
            def.Payloads.Add(payload);
            return def;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
