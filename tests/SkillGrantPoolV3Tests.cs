using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 授予池切 v3 库（feat/grant-pool-v3 本单）：
    /// <para>
    /// **症状**：吸环抽卡发出的 <c>skill_id</c> 是四表 CSV 的旧形态（<c>W01_A01</c>，无变体后缀），而运行时定义
    /// 回查（<c>SkillDefinitionLookup.Find</c> → <c>SkillBaselineLibrary</c>）只认 v3 内置库的带后缀形态
    /// （<c>W01_A01a</c>）⇒ 回查 null ⇒ 环系数（<see cref="ArchetypeRules.RingYearCoefficient"/>）与精调
    /// （<c>TuneInvestmentRules</c>）双双 fail-open 成 ×1。
    /// </para>
    /// <para>
    /// **本单修法**：宿主 <c>SkillSystem.EnsureLoaded</c> 的授予池装配改为「优先 v3 内置库，CSV 仅回退」，
    /// 新增纯函数 <c>SkillSystem.ToSkillDef(SkillDefV3)</c> 做 11 字段投影；投影的两处判据（Type / EffectId）
    /// 落在 Core <see cref="SkillGrantPoolProjection"/>。
    /// </para>
    /// <para>
    /// **测试面说明（为什么一半是源码锁）**：tests 工程只引用 Core（<c>SkillSystem</c> 与池条目类型
    /// <c>SkillDef</c> 都在宿主 Unity 程序集里），所以「宿主怎么接线 / 字段有没有漏搬」只能锁源码文本
    /// （<see cref="SourceLockKit"/>）；「判据算得对不对」「抽签面发出来的 id 能不能查到定义」则用 Core
    /// 真实执行 + 真实随包内置库（<c>CoreTableCatalog.BuiltinLibraryFiles[0]</c>）验证。
    /// </para>
    /// </summary>
    public class SkillGrantPoolV3Tests
    {
        private const string ToSkillDefSig = "internal static SkillDef ToSkillDef(SkillDefV3 def)";
        private const string EnsureLoadedSig = "public static void EnsureLoaded()";
        private const string V3BranchAnchor = "if (v3Defs != null && v3Defs.Count > 0)";

        // ==========================================================================================
        // 一、投影判据（Type 列）
        // ==========================================================================================

        [Fact]
        public void TypeOf_NullDef_ReturnsEmpty_AndRealDefsFollowKind()
        {
            // null 只有「定义库里有空条目」这种脏输入才给得到；显式返回空串（而不是猜 active），
            // 由调用方 ToSkillDef 直接返回 null 丢弃该条，不制造一条假技能。
            Assert.Equal("", SkillGrantPoolProjection.TypeOf(null));

            var defs = LoadLibrary();
            int active = 0, passive = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 d = defs[i];
                string type = SkillGrantPoolProjection.TypeOf(d);
                if (d.Kind == SkillDefKind.Passive)
                {
                    Assert.Equal(SkillIdFormat.TypePassive, type);
                    passive++;
                }
                else
                {
                    Assert.Equal(SkillIdFormat.TypeActive, type);
                    active++;
                }
                // 只认 SkillIdFormat 那一套常量（禁在投影里另写 "active"/"passive" 字面量）
                Assert.True(type == SkillIdFormat.TypeActive || type == SkillIdFormat.TypePassive);
            }
            Assert.True(active > 0 && passive > 0, "内置库应同时含主动与被动，实际 active=" + active + " passive=" + passive);
        }

        // ==========================================================================================
        // 二、投影判据（EffectId 列）：三档推导 + 优先级 + 脏值兜底
        // ==========================================================================================

        [Fact]
        public void EffectIdOf_RealLibrary_UsesPayloadThenEmpowerThenDefault()
        {
            var defs = LoadLibrary();

            // ① 首载荷优先：W10_A03a「冰锥雨」payloads[0].kind = damage
            SkillDefV3 cone = Find(defs, "W10_A03a");
            Assert.NotEmpty(cone.Payloads);
            Assert.Equal(SkillV2Enums.ToWire(cone.Payloads[0].Kind), SkillGrantPoolProjection.EffectIdOf(cone));

            // ② 无载荷 ⇒ empower.attack_payload（W01_A01a「剑气斩」= 空 payloads + launch_projectile）
            SkillDefV3 slash = Find(defs, "W01_A01a");
            Assert.Empty(slash.Payloads);
            Assert.NotNull(slash.Empower);
            Assert.NotNull(slash.Empower.AttackPayload);
            Assert.Equal(SkillV2Enums.ToWire(slash.Empower.AttackPayload.Kind), SkillGrantPoolProjection.EffectIdOf(slash));
            Assert.Equal("launch_projectile", SkillGrantPoolProjection.EffectIdOf(slash));

            // ③ 都没有 ⇒ 旧缺省（被动 W01_P01a：无载荷、无 empower）
            SkillDefV3 passive = Find(defs, "W01_P01a");
            Assert.Empty(passive.Payloads);
            Assert.Null(passive.Empower);
            Assert.Equal(SkillGrantPoolProjection.DefaultEffectId, SkillGrantPoolProjection.EffectIdOf(passive));
            // 缺省值单源：与旧链路 FallbackEffectId 同一个常量（禁新写一份 "damage"）
            Assert.Equal(SkillCatalog.FallbackEffectId, SkillGrantPoolProjection.DefaultEffectId);
        }

        [Fact]
        public void EffectIdOf_PriorityIsPayloadFirst_ThenEmpower_AndDirtyKindFallsBack()
        {
            // 优先级：两者都有时取载荷（v3 载荷 = 主效果；empower 只是投送窗口的携带载荷）
            var both = new SkillDefV3();
            both.SkillId = "CUST_BOTH";
            both.Kind = SkillDefKind.Active;
            both.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff });
            both.Empower = new SkillDefEmpowerV3
            {
                AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage }
            };
            Assert.Equal("apply_buff", SkillGrantPoolProjection.EffectIdOf(both));

            // 脏枚举值（未登记的 kind）：守卫后回落缺省，绝不抛（抛 = 整张授予池被打空）
            var dirty = new SkillDefV3();
            dirty.SkillId = "CUST_DIRTY";
            dirty.Payloads.Add(new SkillDefPayloadV3 { Kind = (SkillPayloadKind)999 });
            Assert.Equal(SkillGrantPoolProjection.DefaultEffectId, SkillGrantPoolProjection.EffectIdOf(dirty));

            // null 定义同样 fail-open
            Assert.Equal(SkillGrantPoolProjection.DefaultEffectId, SkillGrantPoolProjection.EffectIdOf(null));
        }

        [Fact]
        public void EffectIdOf_WholeLibrary_AlwaysOneOfKnownWires()
        {
            var defs = LoadLibrary();
            var known = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < SkillV2Enums.PayloadKindNames.Count; i++) known.Add(SkillV2Enums.PayloadKindNames[i]);
            known.Add(SkillGrantPoolProjection.DefaultEffectId);

            var dist = new SortedDictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < defs.Count; i++)
            {
                string effectId = SkillGrantPoolProjection.EffectIdOf(defs[i]);
                Assert.False(string.IsNullOrEmpty(effectId), "EffectId 不得为空串：" + defs[i].SkillId);
                Assert.True(known.Contains(effectId), "EffectId 不在已知线序列名表内：" + defs[i].SkillId + " → " + effectId);
                int n;
                dist.TryGetValue(effectId, out n);
                dist[effectId] = n + 1;
            }
            int sum = 0;
            foreach (var kv in dist) sum += kv.Value;
            Assert.Equal(defs.Count, sum);   // 一条不漏（防「某些条提前 continue」式漏算）
        }

        // ==========================================================================================
        // 三、池内容等价性：v3 分桶 = 库内该武魂条数；池内 id 全为「非基线形态」且抽签面查得到
        //      （宿主池装配调用的就是同一个 LoadAll()，此处用同一份库按 WuhunId 分桶复算判据）
        // ==========================================================================================

        [Fact]
        public void PoolBuckets_MatchLibraryCounts_AndNoIdIsBaselineShape()
        {
            var defs = LoadLibrary();
            var buckets = new Dictionary<string, List<SkillDefV3>>(StringComparer.Ordinal);
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 d = defs[i];
                List<SkillDefV3> list;
                if (!buckets.TryGetValue(d.WuhunId, out list)) { list = new List<SkillDefV3>(); buckets[d.WuhunId] = list; }
                list.Add(d);
            }

            int sum = 0;
            int sharedBucket = 0;
            foreach (var kv in buckets)
            {
                sum += kv.Value.Count;
                if (string.Equals(kv.Key, SkillDefV3Wire.SharedWuhunId, StringComparison.Ordinal))
                {
                    // 共享说明：池侧按 v3 原样落进 Pool["shared"]，不做第二份 shared_for 展开
                    // （展开单源在 SkillCustomGrantRegistry.EntriesForWuhun）；"shared" 不是真实武魂 id。
                    sharedBucket = kv.Value.Count;
                    for (int i = 0; i < kv.Value.Count; i++)
                    {
                        Assert.StartsWith("SHARED_", kv.Value[i].SkillId, StringComparison.Ordinal);
                    }
                }
                else
                {
                    // 每个真实武魂的每一条 id 都必须是非基线形态（= 与 CSV 旧 id 不同族，旧 id 在 v3 库里查不到）
                    for (int i = 0; i < kv.Value.Count; i++)
                    {
                        string id = kv.Value[i].SkillId;
                        Assert.False(SkillIdFormat.IsCanonical(id), "池内 id 不应是基线规范形态：" + id);
                    }
                }
            }
            Assert.Equal(defs.Count, sum);     // 分桶不重不漏
            Assert.True(sharedBucket > 0, "内置库应含 shared 哨兵条目（池侧原样保留）");
            // 真实武魂桶数 = 退役清单长度（56，全武魂同一份清单）+ 1 个 shared 哨兵桶
            Assert.Equal(SkillBaselineRetirementRules.RetiredWuhunIds.Length, buckets.Count - 1);

            // W01 抽查：池条目 = 库内 W01 全部条目（主动 19 + 被动 9 就是同一份库算出来的数）
            List<SkillDefV3> w01;
            Assert.True(buckets.TryGetValue("W01", out w01));
            int act = 0, pas = 0;
            for (int i = 0; i < w01.Count; i++) { if (w01[i].Kind == SkillDefKind.Passive) pas++; else act++; }
            Assert.Equal(w01.Count, act + pas);
            Assert.True(act > 0 && pas > 0);
            for (int i = 0; i < w01.Count; i++)
            {
                // 「带变体后缀」判据用全仓唯一实现（SkillIdFormat.StripVariantSuffix）
                Assert.True(SkillIdFormat.StripVariantSuffix(w01[i].SkillId).Length > 0,
                    "W01 池条目应带变体后缀：" + w01[i].SkillId);
            }
        }

        [Fact]
        public void PoolIds_AreAllGrantable_AndLookupResolvesThem()
        {
            var defs = LoadLibrary();
            var merged = SkillBaselineMerge.Merge(defs, new List<SkillDefV3>(), out _);
            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(merged);

            var wuhunIds = new List<string>();
            for (int i = 0; i < defs.Count; i++)
            {
                string w = defs[i].WuhunId;
                if (string.Equals(w, SkillDefV3Wire.SharedWuhunId, StringComparison.Ordinal)) continue;
                if (!wuhunIds.Contains(w)) wuhunIds.Add(w);
            }
            Assert.NotEmpty(wuhunIds);

            for (int i = 0; i < wuhunIds.Count; i++)
            {
                string wuhunId = wuhunIds[i];
                // 抽签面（宿主 CustomEntriesOf 的两条装配函数）：主动 + 被动
                var grantable = SkillCustomGrantRegistry.EntriesForWuhun(wuhunId, built.Entries);
                SkillCustomGrantRegistry.CopyPassiveEntriesFor(wuhunId, built.PassiveEntries, grantable);
                var grantableIds = new HashSet<string>(StringComparer.Ordinal);
                for (int k = 0; k < grantable.Count; k++) grantableIds.Add(grantable[k].SkillId);

                // 池内该武魂的每一条 id 都必须能在抽签面找到（否则 = 池里有、抽不到 / 查不到定义的孤儿）
                for (int k = 0; k < defs.Count; k++)
                {
                    SkillDefV3 d = defs[k];
                    if (!string.Equals(d.WuhunId, wuhunId, StringComparison.Ordinal)) continue;
                    Assert.True(grantableIds.Contains(d.SkillId), "池 id 不在抽签面：" + wuhunId + " / " + d.SkillId);
                    // 且 SkillDefinitionLookup.Find 同口径（用户库空 ⇒ 只看内置库）能查到定义 —— 这就是环系数/精调的前提
                    Assert.NotNull(SkillDefinitionLookupRules.Find(defs, d.SkillId));
                }
            }
        }

        // ==========================================================================================
        // 四、抽卡一次：候选与产物都是带后缀 id，且回查得到定义；旧 CSV id 作为阴性对照查不到
        // ==========================================================================================

        [Fact]
        public void GrantOnce_ProducesSuffixedId_ThatResolvesToDefinition()
        {
            var defs = LoadLibrary();
            var merged = SkillBaselineMerge.Merge(defs, new List<SkillDefV3>(), out _);
            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(merged);
            var w01 = SkillCustomGrantRegistry.EntriesForWuhun("W01", built.Entries);
            SkillCustomGrantRegistry.CopyPassiveEntriesFor("W01", built.PassiveEntries, w01);
            Assert.NotEmpty(w01);

            // 招牌名额仍欠（新玩家第一环）+ 强攻 ⇒ 抽签面唯一候选 = 槽位 1 的招牌技（W01_A01a）
            var candidates = SkillGrantRules.BuildRandomCandidates(
                w01, true, "强攻", delegate (SkillGrantEntry e) { return false; }, 1, true, null);
            Assert.NotEmpty(candidates);
            int pick = SkillGrantRules.PickWeightedIndex(candidates, 0.0f);
            Assert.True(pick >= 0, "候选非空时必定能抽出下标");

            string grantedId = candidates[pick].SkillId;
            Assert.True(SkillIdFormat.StripVariantSuffix(grantedId).Length > 0, "抽卡产物必须是带变体后缀的 v3 id：" + grantedId);
            Assert.False(SkillIdFormat.IsCanonical(grantedId));

            // 本单的核心前提：带后缀 id 查得到定义（环系数/精调才有输入）
            Assert.NotNull(SkillDefinitionLookupRules.Find(defs, grantedId));

            // 阴性对照：旧 CSV 形态 id 在 v3 库里查不到 ⇒ 换源前那条链注定 fail-open ×1
            Assert.Null(SkillDefinitionLookupRules.Find(defs, "W01_A01"));
            Assert.Null(SkillDefinitionLookupRules.Find(defs, SkillIdFormat.BuildActive("W01", 1)));
        }

        [Fact]
        public void GrantSweep_EverySchoolAndType_OnlyProducesResolvableIds()
        {
            var defs = LoadLibrary();
            var merged = SkillBaselineMerge.Merge(defs, new List<SkillDefV3>(), out _);
            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(merged);

            string[] schools = { "强攻", "敏攻", "控制", "防御", "辅助", "治疗" };
            var wuhunIds = new List<string>();
            for (int i = 0; i < defs.Count; i++)
            {
                string w = defs[i].WuhunId;
                if (string.Equals(w, SkillDefV3Wire.SharedWuhunId, StringComparison.Ordinal)) continue;
                if (!wuhunIds.Contains(w)) wuhunIds.Add(w);
            }

            int produced = 0;
            for (int i = 0; i < wuhunIds.Count; i++)
            {
                var entries = SkillCustomGrantRegistry.EntriesForWuhun(wuhunIds[i], built.Entries);
                SkillCustomGrantRegistry.CopyPassiveEntriesFor(wuhunIds[i], built.PassiveEntries, entries);
                for (int s = 0; s < schools.Length; s++)
                {
                    for (int wantActive = 1; wantActive >= 0; wantActive--)
                    {
                        for (int ring = 1; ring <= SkillSlotRules.MaxSlots; ring++)
                        {
                            var candidates = SkillGrantRules.BuildRandomCandidates(
                                entries, wantActive == 1, schools[s],
                                delegate (SkillGrantEntry e) { return false; }, ring, true, null);
                            for (int k = 0; k < candidates.Count; k++)
                            {
                                string id = candidates[k].SkillId;
                                Assert.NotNull(SkillDefinitionLookupRules.Find(defs, id));
                                Assert.False(SkillIdFormat.IsCanonical(id), "抽签候选不应是基线规范形态：" + id);
                                produced++;
                            }
                        }
                    }
                }
            }
            Assert.True(produced > 0, "抽签扫描应至少产出一个候选（否则本用例空转）");
        }

        // ==========================================================================================
        // 五、宿主接线源码锁
        // ==========================================================================================

        [Fact]
        public void SourceLock_ToSkillDef_MapsEveryFieldOfPoolEntry()
        {
            string host = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));

            // ① 池条目类型的字段清单以源码为真源（禁在测试里手抄一份，数据类字段变更必须同步到投影）
            string classBlock = SourceLockKit.ExtractBracedBlockAfter(host, "public class SkillDef", "池条目类型");
            var fields = new List<string>();
            foreach (Match m in Regex.Matches(classBlock, @"public\s+(?:string|float|int)\s+(\w+)\s*;"))
            {
                fields.Add(m.Groups[1].Value);
            }
            // 工单表格按 12/13 字段写，实际类型只有 11 个字段（无 DisplayDesc / AnimSpec）：此处钉死差异，
            // 将来谁给 SkillDef 加字段就必须回来补投影（否则池条目带缺省值进授予链）。
            Assert.Equal(11, fields.Count);

            // ② 投影体逐字段赋值（漏一个 = 该字段永远缺省，且「一条都编译得过」）
            string body = SourceLockKit.ExtractMethodBody(host, ToSkillDefSig);
            for (int i = 0; i < fields.Count; i++)
            {
                Assert.Contains(fields[i] + " = ", body);
            }
            // ③ 两处判据委托 Core 单源（禁在宿主再写一份 type / effectId 推导）
            Assert.Contains("SkillGrantPoolProjection.TypeOf(def)", body);
            Assert.Contains("SkillGrantPoolProjection.EffectIdOf(def)", body);
            Assert.DoesNotContain("SkillIdFormat.TypeActive", body);
            Assert.DoesNotContain("SkillIdFormat.TypePassive", body);
            // ④ EffectText 恒空（v3 无此列；有消费点需要文本就走表现表）
            Assert.Contains("EffectText = \"\"", body);
            // ⑤ 纯函数：不读盘 / 不读库 / 不碰静态池
            Assert.DoesNotContain("LoadAll", body);
            Assert.DoesNotContain("Pool.Clear", body);
            Assert.DoesNotContain("Pool[", body);
            Assert.DoesNotContain("PoolOf", body);
            Assert.DoesNotContain("Catalog", body);
            Assert.DoesNotContain("EnsureLoaded", body);
        }

        [Fact]
        public void SourceLock_EnsureLoaded_PrefersV3AndKeepsCsvAsFallback()
        {
            string host = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            string ensure = SourceLockKit.ExtractMethodBody(host, EnsureLoadedSig);

            // ① v3 读取 + 分支 + 投影调用都在 EnsureLoaded 体内
            Assert.Contains("v3Defs = SkillBaselineLibrary.LoadAll();", ensure);
            Assert.Contains(V3BranchAnchor, ensure);
            Assert.Contains("ToSkillDef(v3Defs[i])", ensure);

            // ② 顺序：先清池 → 再读 v3 库
            int poolClear = ensure.IndexOf("Pool.Clear();", StringComparison.Ordinal);
            int loadAll = ensure.IndexOf("v3Defs = SkillBaselineLibrary.LoadAll();", StringComparison.Ordinal);
            Assert.True(poolClear >= 0 && loadAll > poolClear, "必须先 Pool.Clear 再装 v3（poolClear=" + poolClear + " loadAll=" + loadAll + "）");

            // ③ v3 分支体：不得套用 CSV 面的退役判据（套上 = 56 个武魂 id 全滤掉 ⇒ 池清零）
            string v3Block = SourceLockKit.ExtractBracedBlockAfter(host, V3BranchAnchor, "v3 授予池分支");
            Assert.DoesNotContain("FilterRetired(", v3Block);
            Assert.DoesNotContain("IsRetiredWuhun(", v3Block);
            Assert.DoesNotContain("IsRetiredPassiveSkill(", v3Block);
            Assert.Contains("ToSkillDef(v3Defs[i])", v3Block);

            // ④ 回退分支（else）：原 CSV 入池循环一字不动地留着 —— 池源退回 Catalog.Definitions，
            //    被动池侧退役仍只在那一支，且回退必须有可检索的告警（不许静默降级）。
            int v3End = ensure.IndexOf(v3Block, StringComparison.Ordinal) + v3Block.Length;
            int elseAt = ensure.IndexOf("else", v3End, StringComparison.Ordinal);
            Assert.True(elseAt > v3End, "v3 分支之后必须紧跟 else 回退分支");
            string elseBlock = SourceLockKit.ExtractBracedBlockAfter(ensure.Substring(elseAt), "else", "CSV 回退分支");
            Assert.Contains("var catalogDefs = Catalog.Definitions;", elseBlock);
            Assert.Contains("SkillBaselineRetirementRules.IsRetiredPassiveSkill(cd.SkillId)", elseBlock);
            Assert.Contains("DouluoPlugin.Log.LogWarning(\"[Skills] v3 内置技能库为空或不可用", ensure);

            // ⑤ 与既有锁一致：Catalog / 行表 / 计划表三条注册点仍无条件执行（v3 分支不断它们）
            Assert.Contains("SkillPrimitiveRunner.RegisterDefinitions(activeRows);", ensure);
            Assert.Contains("PassiveRuntime.RegisterDefinitions(passiveRows);", ensure);
            Assert.Contains("Catalog = SkillCatalog.CreateFromV2Rows(activeRows, passiveRows", ensure);
            Assert.Equal(1, CountOf(ensure, "FilterRetired("));
            Assert.Equal(1, CountOf(ensure, "IsRetiredPassiveSkill("));
            Assert.Equal(0, CountOf(ensure, "IsRetiredWuhun("));
        }

        // ==========================================================================================
        // 辅助
        // ==========================================================================================

        private static List<SkillDefV3> LoadLibrary()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            return new List<SkillDefV3>(result.Defs);
        }

        private static SkillDefV3 Find(List<SkillDefV3> defs, string skillId)
        {
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("内置库里找不到技能：" + skillId);
            return null;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path, new UTF8Encoding(false));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                int i = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (i < 0) return count;
                count++;
                at = i + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
