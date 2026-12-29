using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 可视化成长路线 · B3（2026-12-23，spec §3.3 / §8.2 / §9 B3）：**授予链接入**的源码锁。
    ///
    /// tests 不引用插件程序集（Unity 侧宿主行为只能源码锁）；纯规则真值表由 `tests/GrowthRouteGrantRulesTests.cs` 承担，
    /// 基线逐位等价由 `tests/SkillGrantFromRingTests.cs`（**零改动全绿**）承担。本文件只钉「宿主接线有没有接上、接错了没」：
    ///   ① 插点位置：第 7 环真身之后、`FindFixed` 之前（entries / isLearned 已就绪）；
    ///   ② 判据单源：只调 `GrowthRouteGrantRules.Decide`，失败文案只取 `GrowthRouteGrantRules.MissTextZh`（宿主不抄第二份）；
    ///   ③ 命中分支：原 `ApplyGrant` 链直授 + `Audit` + 直接 return，位于 `FindFixed` 之前，命中分支内不掷随机；
    ///   ④ 失败回退：`IsAuditWarn` 守门 → `AuditWarn`（不静默）→ **不 return**，照常落回原规则（spec §5.2 末两行）；
    ///   ⑤ 路线只作用于吸环（spec §3.3【已定】）：4 参重载（吸环）`applyRoute=true`、3 参重载（管理员随机直授）`false`；
    ///      Reroll 补发不接路线（spec §3.4）；
    ///   ⑥ 零新 catch（Gate b 棘轮）：路线块 / 只读视图体内零 catch；共用壳只留原那 1 个 EnsureTrueBody catch；
    ///   ⑦ `GrantPoolViewOf` 只读视图（spec §6.4 / §9 B3）：复用 PoolOf / CustomEntriesOf / BuildGrantEntries（禁第二套池装配）；
    ///   ⑧ 无路线 ⇒ 原链结构一字未改（FindFixed → 招牌 → 候选 → 均匀/加权拨号 → ApplyGrant，顺序不变）。
    /// </summary>
    public sealed class SkillSystemGrowthRouteWiringLockTests
    {
        private const string CoreSig = "private static LearnedSkill GrantFromRingCore(";
        private const string ShellSig = "private static LearnedSkill GrantFromRingWithHealth(";
        private const string ViewSig = "public static bool GrantPoolViewOf(string wuhunId, out List<GrantPoolViewEntry> view)";

        // ============================================================================================
        // ① 插点位置
        // ============================================================================================

        [Fact]
        public void SourceLock_RouteDecision_SitsAfterTrueBody_AndBeforeFindFixed()
        {
            string host = SourceLockKit.StripComments(ReadSource("src/SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, CoreSig);

            int tbAt = body.IndexOf("SkillSlotRules.ShouldGrantTrueBody(", StringComparison.Ordinal);
            int entriesAt = body.IndexOf("var entries = BuildGrantEntries(pool, custom);", StringComparison.Ordinal);
            int learnedAt = body.IndexOf("var isLearned = new Func<SkillGrantEntry, bool>(", StringComparison.Ordinal);
            int routeAt = body.IndexOf("GrowthRouteGrantRules.Decide(", StringComparison.Ordinal);
            int fixedAt = body.IndexOf("SkillGrantRules.FindFixed(", StringComparison.Ordinal);

            Assert.True(tbAt >= 0, "找不到第 7 环真身分支（ShouldGrantTrueBody）");
            Assert.True(entriesAt >= 0, "找不到池装配（BuildGrantEntries）");
            Assert.True(learnedAt >= 0, "找不到已学判据（isLearned）");
            Assert.True(routeAt > 0, "GrantFromRingCore 体内找不到 GrowthRouteGrantRules.Decide（路线判定没接上）");
            Assert.True(fixedAt > 0, "GrantFromRingCore 体内找不到 SkillGrantRules.FindFixed");
            Assert.True(tbAt < routeAt, "第 7 环真身直授必须先于路线判定（spec §3.5：第 7 槽不参与路线）");
            Assert.True(entriesAt < routeAt && learnedAt < routeAt, "路线判定需要 entries / isLearned，必须排在它们之后");
            Assert.True(routeAt < fixedAt, "路线判定必须排在 FindFixed 之前（优先级：路线 > 必定环 fixed_ring > 招牌 > 随机）");
        }

        // ============================================================================================
        // ② 判据单源（Decide / MissTextZh）
        // ============================================================================================

        [Fact]
        public void SourceLock_Decide_CalledOnce_WithRouteModelAndRingInputs()
        {
            string host = SourceLockKit.StripComments(ReadSource("src/SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, CoreSig);

            Assert.Equal(1, CountOf(body, "GrowthRouteGrantRules.Decide("));
            Assert.Contains("GrowthRouteRuntime.CurrentRoute(soul)", body);

            int decideAt = body.IndexOf("GrowthRouteGrantRules.Decide(", StringComparison.Ordinal);
            int semi = body.IndexOf(';', decideAt);
            Assert.True(semi > decideAt, "Decide 调用没有以分号收尾（提取失败）");
            string call = body.Substring(decideAt, semi - decideAt);

            // 入参逐项对得上 spec §3.2 签名（路线模型 + 当前武魂 + 环序 + 环年 + 池 + 已学判据）
            Assert.Contains("route.WuhunId", call);
            Assert.Contains("route.Slots", call);
            Assert.Contains("soul.SoulId", call);
            Assert.Contains("soul.RingsAbsorbed", call);
            Assert.Contains("ringYear", call);
            Assert.Contains("entries", call);
            Assert.Contains("isLearned", call);
        }

        [Fact]
        public void SourceLock_MissWording_ComesFromCore_NoLocalCopy()
        {
            string host = SourceLockKit.StripComments(ReadSource("src/SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, CoreSig);

            // 失败原因文案单源 GrowthRouteGrantRules.MissTextZh：宿主不得自己抄一份中文（两处必然分叉）
            Assert.Contains("GrowthRouteGrantRules.MissTextZh(routeHit.Miss)", body);
            foreach (string zh in new[]
                     {
                         "无路线", "路线属于别的武魂", "路线该槽为空", "第 7 魂技固定为武魂真身",
                         "技能定义已不存在", "技能已学会", "最低年份未达到"
                     })
            {
                Assert.DoesNotContain(zh, body);
            }
        }

        // ============================================================================================
        // ③ 命中分支：直授 + 审计 + return，早于 FindFixed、不掷随机
        // ============================================================================================

        [Fact]
        public void SourceLock_RouteHit_AppliesOriginalGrantChain_AndReturnsBeforeFindFixed()
        {
            string host = SourceLockKit.StripComments(ReadSource("src/SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, CoreSig);

            int fixedAt = body.IndexOf("SkillGrantRules.FindFixed(", StringComparison.Ordinal);
            int hitAt = body.IndexOf("if (routeHit.Entry != null)", StringComparison.Ordinal);
            Assert.True(hitAt > 0, "找不到路线命中分支（if (routeHit.Entry != null)）");
            Assert.True(hitAt < fixedAt, "路线命中分支必须在 FindFixed 之前");

            string hitBlock = SourceLockKit.ExtractBracedBlockAfter(body, "if (routeHit.Entry != null)", "路线命中分支");
            // 走原授予路径（不另写一套落记录）
            Assert.Contains("ApplyGrant(soul, learned, routeHit.Entry, affixCsv, ringYear)", hitBlock);
            Assert.Contains("return routeSkill;", hitBlock);
            Assert.Contains("Audit(\"[Grant] 路线直授：", hitBlock);
            // 命中即直授：不查必定环、不掷随机（spec §3.3「不掷随机」）
            Assert.DoesNotContain("FindFixed", hitBlock);
            Assert.DoesNotContain("Random", hitBlock);

            // 位置口径（源码先后）：命中分支的 return 必须落在 FindFixed 之前，随机拨号必须在其之后
            int retAt = body.IndexOf("return routeSkill;", StringComparison.Ordinal);
            int randomAt = body.IndexOf("UnityEngine.Random.value", StringComparison.Ordinal);
            int rangeAt = body.IndexOf("UnityEngine.Random.Range(0, candidates.Count)", StringComparison.Ordinal);
            Assert.True(retAt > hitAt && retAt < fixedAt, "路线命中分支的 return 必须在 FindFixed 之前");
            Assert.True(randomAt > retAt, "路线命中后不得掷随机：Random.value 必须排在路线分支之后");
            Assert.True(rangeAt > retAt, "路线命中后不得走均匀整数拨号：Random.Range 必须排在路线分支之后");
        }

        // ============================================================================================
        // ④ 失败回退：AuditWarn（不静默）+ 不 return，照常落回原规则
        // ============================================================================================

        [Fact]
        public void SourceLock_RouteMiss_AuditWarnThenFallsBackToLegacyRules()
        {
            string host = SourceLockKit.StripComments(ReadSource("src/SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, CoreSig);

            const string anchor = "if (GrowthRouteGrantRules.IsAuditWarn(routeHit.Miss))";
            int warnAt = body.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(warnAt > 0, "找不到路线未命中告警门（GrowthRouteGrantRules.IsAuditWarn(routeHit.Miss)）");
            int fixedAt = body.IndexOf("SkillGrantRules.FindFixed(", StringComparison.Ordinal);
            Assert.True(warnAt < fixedAt, "未命中告警必须早于必定环判定（告警后照常回退原规则）");

            string warnBlock = SourceLockKit.ExtractBracedBlockAfter(body, anchor, "路线未命中告警分支");
            Assert.Contains("AuditWarn(\"[Grant] 路线安排未命中（", warnBlock);
            Assert.Contains("routeHit.Miss", warnBlock);
            // 告警分支不得 return / break / continue：必须落回原规则（spec §5.2「回退：先看 Y 是否命中（FindFixed），再招牌/随机」）
            Assert.DoesNotContain("return ", warnBlock);
            Assert.DoesNotContain("break;", warnBlock);
            Assert.DoesNotContain("continue;", warnBlock);
        }

        // ============================================================================================
        // ⑤ 路线只作用于吸环；管理员直授与 Reroll 补发不读路线
        // ============================================================================================

        [Fact]
        public void SourceLock_RouteGate_OnlyRingAbsorptionPathsReadIt()
        {
            string host = SourceLockKit.StripComments(ReadSource("src/SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, CoreSig);

            // 路线块整段包在 if (applyRoute) 内
            const string gate = "if (applyRoute)";
            int gateAt = body.IndexOf(gate, StringComparison.Ordinal);
            int decideAt = body.IndexOf("GrowthRouteGrantRules.Decide(", StringComparison.Ordinal);
            int retAt = body.IndexOf("return routeSkill;", StringComparison.Ordinal);
            Assert.True(gateAt >= 0, "找不到路线开关（if (applyRoute)）");
            Assert.True(gateAt < decideAt, "路线判定必须在 if (applyRoute) 块内（门在判定之前）");
            Assert.True(SourceLockKit.IsInsideBracedBlock(body, gateAt, decideAt), "Decide 不在 if (applyRoute) 块内");
            Assert.True(SourceLockKit.IsInsideBracedBlock(body, gateAt, retAt), "路线命中 return 不在 if (applyRoute) 块内");

            // 共用壳把开关原样传给 GrantFromRingCore（两条公开重载只差这个布尔）
            string shell = SourceLockKit.ExtractMethodBody(host, ShellSig);
            Assert.Contains("GrantFromRingCore(soul, affixCsv, forceType, ringYear, applyRoute)", shell);

            // 吸环 = 4 参重载（applyRoute=true）：SoulRing.AbsorbYear + dd_absorb
            string soulRing = SourceLockKit.StripComments(ReadSource("src/SoulRing.cs"));
            Assert.Contains("SkillSystem.GrantFromRing(soul, affixCsv, null, year)", soulRing);
            string plugin = SourceLockKit.StripComments(ReadSource("src/DouluoDalu.cs"));
            Assert.Contains("SkillSystem.GrantFromRing(this, \"\", null, year)", plugin);

            // 管理员随机直授 = 3 参重载（applyRoute=false）：dd_learnskill / AdminOps 随机循环 → 不读路线
            string console = SourceLockKit.StripComments(ReadSource("src/ConsoleCommands.cs"));
            Assert.Contains("SkillSystem.GrantFromRing(soul, affix, force);", console);
            string admin = SourceLockKit.StripComments(ReadSource("src/AdminOps.cs"));
            Assert.Contains("SkillSystem.GrantFromRing(soul, \"\", force);", admin);

            // Reroll 补发不接路线（spec §3.4：无生产调用方；将来恢复应在 Core PlanRerollSupplement 的 fixed 段之前加）
            string reroll = SourceLockKit.ExtractMethodBody(host, "public static int SupplementAfterReroll(");
            Assert.DoesNotContain("GrowthRoute", reroll);
        }

        // ============================================================================================
        // ⑥ 零新 catch（Gate b 棘轮）
        // ============================================================================================

        [Fact]
        public void SourceLock_NoNewCatch_InRouteBlockOrPoolView()
        {
            string host = SourceLockKit.StripComments(ReadSource("src/SkillSystem.cs"));

            // 路线块所在方法体（GrantFromRingCore）：零 catch
            string body = SourceLockKit.ExtractMethodBody(host, CoreSig);
            Assert.DoesNotContain("catch", body);

            // 共用壳只留原 EnsureTrueBody 那一个 catch（从 4 参重载原样搬来，总数不变）
            string shell = SourceLockKit.ExtractMethodBody(host, ShellSig);
            Assert.Equal(1, CountOf(shell, "catch ("));
            Assert.Contains("EnsureTrueBody", shell);

            // 只读视图：零 catch（失败走返回值）
            string view = SourceLockKit.ExtractMethodBody(host, ViewSig);
            Assert.DoesNotContain("catch", view);
        }

        // ============================================================================================
        // ⑦ GrantPoolViewOf 只读视图（spec §6.4 / §9 B3）
        // ============================================================================================

        [Fact]
        public void SourceLock_PoolView_ReusesSinglePoolAssembly_AndSnapshotDefs()
        {
            string host = SourceLockKit.StripComments(ReadSource("src/SkillSystem.cs"));
            string view = SourceLockKit.ExtractMethodBody(host, ViewSig);

            // 池装配唯一：复用 PoolOf / CustomEntriesOf / BuildGrantEntries（禁在视图里另拼一套条目）
            Assert.Contains("PoolOf(wuhunId)", view);
            Assert.Contains("CustomEntriesOf(wuhunId)", view);
            Assert.Contains("BuildGrantEntries(pool, custom)", view);
            Assert.DoesNotContain("new SkillGrantEntry", view);
            Assert.DoesNotContain("SkillCustomGrantRegistry", view);
            Assert.DoesNotContain("LoadAll(", view);   // 禁按行重读盘 / 整库深拷贝

            // 每条携带：定义指针（只读快照）+ 线值 acquire_mode + 自定义来源判据（单源 IsBuiltinSkillId）
            Assert.Contains("s_defsById.TryGetValue(e.SkillId, out def)", view);
            Assert.Contains("SkillDefV3Wire.AcquireToWire(def.AcquireMode)", view);
            Assert.Contains("IsCustom = !IsBuiltinSkillId(e.SkillId)", view);
            Assert.Contains("Entry = e,", view);
            Assert.Contains("Def = def", view);

            // 定义快照与 id 集合同批清填（定义库加载点唯一；三处清场与 s_builtinSkillIds 同链）
            Assert.Contains(
                "private static readonly Dictionary<string, SkillDefV3> s_defsById = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);",
                host);
            string load = SourceLockKit.ExtractMethodBody(
                host, "private static SkillCustomRegistryResult LoadCustomDefinitions(");
            Assert.Equal(3, CountOf(load, "s_defsById.Clear();"));
            Assert.Contains("if (!s_defsById.ContainsKey(snapDef.SkillId)) s_defsById[snapDef.SkillId] = snapDef;", load);
        }

        [Fact]
        public void SourceLock_PoolView_DedupesSkillId_FirstWins()
        {
            // B12 · 2026-12-23：授予池对同一 skill_id 重复入池（内置「baseline-migration」主动/被动同时落在
            // Pool 与 CustomEntriesOf 两条链上 ⇒ BuildGrantEntries 拼出 2× 条目），选技界面据此排重行。
            // 视图层按 skill_id 去重（首份胜、保基线在前）；这是视图的展示契约，不改抽签池本体。
            string host = SourceLockKit.StripComments(ReadSource("src/SkillSystem.cs"));
            string view = SourceLockKit.ExtractMethodBody(host, ViewSig);
            Assert.Contains("HashSet<string>(StringComparer.Ordinal)", view);
            Assert.Contains("!seenIds.Add(e.SkillId)) continue;", view);

            // 真变异：把去重守卫换成恒假 ⇒ 锁必红
            string mutated = SourceLockKit.StripComments(view).Replace(
                "if (!string.IsNullOrEmpty(e.SkillId) && !seenIds.Add(e.SkillId)) continue;",
                "if (false) continue;");
            Assert.NotEqual(SourceLockKit.StripComments(view), mutated);
            Assert.DoesNotContain("!seenIds.Add(e.SkillId)) continue;", mutated, StringComparison.Ordinal);
        }

        // ============================================================================================
        // ⑧ 无路线 ⇒ 原链结构一字未改（顺序锁）
        // ============================================================================================

        [Fact]
        public void SourceLock_LegacyChain_UnchangedAndOrdered_AfterRouteBlock()
        {
            string host = SourceLockKit.StripComments(ReadSource("src/SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, CoreSig);

            int fixedAt = body.IndexOf("SkillGrantRules.FindFixed(", StringComparison.Ordinal);
            int sigAt = body.IndexOf("SkillGrantRules.NeedsSignature(", StringComparison.Ordinal);
            int candAt = body.IndexOf("SkillGrantRules.BuildRandomCandidates(", StringComparison.Ordinal);
            int uniformAt = body.IndexOf("SkillGrantRules.IsUniformWeights(", StringComparison.Ordinal);
            int applyAt = body.IndexOf("return ApplyGrant(soul, learned, candidates[pick], affixCsv, ringYear);", StringComparison.Ordinal);

            Assert.True(fixedAt > 0 && sigAt > fixedAt, "必定环 → 招牌 顺序被改动");
            Assert.True(candAt > sigAt, "招牌 → 随机候选 顺序被改动");
            Assert.True(uniformAt > candAt, "随机候选必须先建好再拨号");
            Assert.True(applyAt > uniformAt, "随机落记录必须最后调用 ApplyGrant");

            // 505 基线逐位等价的结构前提：均匀权重时仍走旧的均匀整数拨号
            Assert.Contains("UnityEngine.Random.Range(0, candidates.Count)", body);
            // 路线判定只是前插，不改变上面任何一步（且整段在 if (applyRoute) 内，见 ⑤）
            int decideAt = body.IndexOf("GrowthRouteGrantRules.Decide(", StringComparison.Ordinal);
            Assert.True(decideAt < fixedAt);
        }

        // ============================================================================================
        // ⑨ B5 · M1（2026-12-23）：招牌豁免集 = fixedIds ∪ 路线槽（路线直授的主动不吃招牌名额）
        // ============================================================================================

        [Fact]
        public void SourceLock_SignatureExempt_UnionsRouteSlots_ForNeedsSignature()
        {
            string host = SourceLockKit.StripComments(ReadSource("src/SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, CoreSig);

            Assert.Contains("string[] routeSignatureSlots = null;", body);
            Assert.Contains("GrowthRouteGrantRules.SignatureExemptIds(fixedIds, routeSignatureSlots)", body);
            Assert.Contains("SkillGrantRules.NeedsSignature(ActiveSkillIdsOf(learned),", body);
            // 旧写法（裸 fixedIds）不得回来
            Assert.DoesNotContain("NeedsSignature(ActiveSkillIdsOf(learned), fixedIds)", body);

            int gateAt = body.IndexOf("if (applyRoute)", StringComparison.Ordinal);
            int assignAt = body.IndexOf("routeSignatureSlots = route.Slots;", StringComparison.Ordinal);
            int decideAt = body.IndexOf("GrowthRouteGrantRules.Decide(", StringComparison.Ordinal);
            int sigAt = body.IndexOf("SkillGrantRules.NeedsSignature(", StringComparison.Ordinal);
            Assert.True(assignAt > gateAt && assignAt < decideAt, "routeSignatureSlots 赋值必须在 if (applyRoute) 块内且早于 Decide");
            Assert.True(SourceLockKit.IsInsideBracedBlock(body, gateAt, assignAt), "routeSignatureSlots 赋值不在 if (applyRoute) 块内");
            Assert.True(sigAt > decideAt, "NeedsSignature 仍必须在路线块之后（原链顺序不得变）");
            // 单源：并集在 Core（宿主不得自拼第二份）
            Assert.Equal(1, CountOf(body, "GrowthRouteGrantRules.SignatureExemptIds("));
        }

        [Fact]
        public void SourceLock_DefSnapshotLookup_IsLightweight_NoPoolReload()
        {
            // B5 · m12：工坊拼一行黄字名字不得触发整库重载 ⇒ 轻量定义快照口（只读、零 catch）
            string host = SourceLockKit.StripComments(ReadSource("src/SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, "public static bool TryGetDefSnapshot(string skillId, out SkillDefV3 def)");
            Assert.Contains("s_defsById.TryGetValue(skillId, out found)", body);
            Assert.Contains("EnsureLoaded();", body);
            Assert.DoesNotContain("LoadCustomDefinitions", body);
            Assert.DoesNotContain("LoadAll(", body);
            Assert.DoesNotContain("catch", body);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                n++;
                idx += needle.Length;
            }
            return n;
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
