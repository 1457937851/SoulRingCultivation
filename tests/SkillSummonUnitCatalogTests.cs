using DouluoDalu;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // m13「召唤抽象 + 工坊并入」片 1：工坊可选真单位怪池（SkillSummonUnitCatalog）单源与归一化锁。
    // 纯 Core 无 Unity 引用，可离线跑。本组是「工坊 unit= 五链同源」的数据面底座：
    //   ① 怪池 = 5 只（m13 起手 4 + m14 S03 波 +Skeleton）、顺序稳定（编辑器下拉顺序）；
    //   ② wire 全小写（payload 参数值语法只收 a-z0-9_）；
    //   ③ TryNormalize 大小写不敏感 + 中文别名反查 → 精确 prefab 名；
    //   ④ 空串 = 未设（幻影），非法值 = 拒（lint 红 + 运行时回落幻影）；
    //   ⑤ Boss 安全锁 `BossMechanicRules.SummonUnitPrefabWhitelist` 与本表 SetEquals（单源派生，不手抄第二份）。
    public sealed class SkillSummonUnitCatalogTests
    {
        // ---------- ① 怪池身份 ----------

        [Fact]
        public void Entries_AreExactlyFiveVanillaSummonUnits_InStableOrder()
        {
            Assert.Equal(5, SkillSummonUnitCatalog.Count);
            Assert.Equal(
                new[] { "Blob", "Seeker", "Charred_Melee_Fader", "Charred_Archer_Fader", "Skeleton" },
                SkillSummonUnitCatalog.PrefabNames);
        }

        [Fact]
        public void Entries_AreDistinct_WithAliasAndSourceEvidence()
        {
            var seen = new HashSet<string>(System.StringComparer.Ordinal);
            var aliases = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (SkillSummonUnitEntry e in SkillSummonUnitCatalog.Entries)
            {
                Assert.False(string.IsNullOrEmpty(e.Prefab));
                Assert.Equal(e.Prefab, e.Prefab.Trim());
                Assert.True(seen.Add(e.Prefab), "prefab 重复登记: " + e.Prefab);
                Assert.False(string.IsNullOrEmpty(e.Alias));
                Assert.True(aliases.Add(e.Alias), "中文别名重复: " + e.Alias);
                // 取证链：每条都必须带 prefab 名清单的文件行号（禁「无出处的猜名」）
                Assert.Contains("char-top-prefabs.txt:", e.Source);
                Assert.Contains(e.Prefab, e.Source);
            }
        }

        [Fact]
        public void ParamKey_IsUnit()
        {
            Assert.Equal("unit", SkillSummonUnitCatalog.ParamKey);
            Assert.Equal("", SkillSummonUnitCatalog.UnsetOption);
        }

        [Fact]
        public void PrefabNameConstants_AreTheSingleLiteralSource()
        {
            // 五个字面量只在 catalog 出现一次；BossMechanicRules 的 public 常量是转发（值必须一致）
            Assert.Equal("Blob", SkillSummonUnitCatalog.PrefabBlob);
            Assert.Equal("Seeker", SkillSummonUnitCatalog.PrefabSeeker);
            Assert.Equal("Charred_Melee_Fader", SkillSummonUnitCatalog.PrefabCharredMeleeFader);
            Assert.Equal("Charred_Archer_Fader", SkillSummonUnitCatalog.PrefabCharredArcherFader);
            Assert.Equal("Skeleton", SkillSummonUnitCatalog.PrefabSkeleton);
            Assert.Equal(SkillSummonUnitCatalog.PrefabBlob, BossMechanicRules.SummonUnitPrefabBlob);
            Assert.Equal(SkillSummonUnitCatalog.PrefabSeeker, BossMechanicRules.SummonUnitPrefabSeeker);
            Assert.Equal(SkillSummonUnitCatalog.PrefabCharredMeleeFader, BossMechanicRules.SummonUnitPrefabCharredMeleeFader);
            Assert.Equal(SkillSummonUnitCatalog.PrefabCharredArcherFader, BossMechanicRules.SummonUnitPrefabCharredArcherFader);
            Assert.Equal(SkillSummonUnitCatalog.PrefabSkeleton, BossMechanicRules.SummonUnitPrefabSkeleton);
        }

        // ---------- ② 可写入形式 ----------

        [Fact]
        public void ParamOptions_StartWithUnset_ThenLowercaseWritables()
        {
            IReadOnlyList<string> options = SkillSummonUnitCatalog.ParamOptions;
            Assert.Equal(6, options.Count);
            Assert.Equal("", options[0]);   // 首项 = 幻影（未设）
            Assert.Equal(new[] { "", "blob", "seeker", "charred_melee_fader", "charred_archer_fader", "skeleton" }, options);
        }

        [Fact]
        public void WritableOf_LowercasesWhitelistedNames_AndRejectsOthers()
        {
            Assert.Equal("charred_melee_fader", SkillSummonUnitCatalog.WritableOf("Charred_Melee_Fader"));
            Assert.Equal("blob", SkillSummonUnitCatalog.WritableOf("Blob"));
            Assert.Equal("", SkillSummonUnitCatalog.WritableOf("BlobElite"));
            Assert.Equal("", SkillSummonUnitCatalog.WritableOf(""));
            Assert.Equal("", SkillSummonUnitCatalog.WritableOf(null));
        }

        [Fact]
        public void ParamOptions_AreAllLowercaseIdentifiers()
        {
            // payload 参数值语法只收小写标识符：任一选项写不进去 = 编辑器下发送不进去（刷单坑）
            foreach (string opt in SkillSummonUnitCatalog.ParamOptions)
            {
                Assert.Equal(opt, opt.ToLowerInvariant());
                if (opt.Length == 0) continue;
                foreach (char c in opt)
                {
                    Assert.True((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_',
                        "选项「" + opt + "」含非标识符字符 '" + c + "'");
                }
            }
        }

        // ---------- ③ 归一化 ----------

        [Fact]
        public void TryNormalize_AcceptsWireAliasAndExactName_CaseInsensitive()
        {
            string prefab;
            Assert.True(SkillSummonUnitCatalog.TryNormalize("charred_melee_fader", out prefab));
            Assert.Equal("Charred_Melee_Fader", prefab);

            Assert.True(SkillSummonUnitCatalog.TryNormalize("Charred_Melee_Fader", out prefab));
            Assert.Equal("Charred_Melee_Fader", prefab);

            Assert.True(SkillSummonUnitCatalog.TryNormalize("  SEEKER  ", out prefab));
            Assert.Equal("Seeker", prefab);

            // 中文别名反查（编辑器/描述路径），仍还原成精确 prefab 名
            Assert.True(SkillSummonUnitCatalog.TryNormalize("灰烬弓手", out prefab));
            Assert.Equal("Charred_Archer_Fader", prefab);

            Assert.True(SkillSummonUnitCatalog.TryNormalize("软泥", out prefab));
            Assert.Equal("Blob", prefab);
        }

        [Fact]
        public void TryNormalize_RejectsOutOfPoolNames()
        {
            string prefab;
            Assert.False(SkillSummonUnitCatalog.TryNormalize(null, out prefab));
            Assert.Equal("", prefab);
            Assert.False(SkillSummonUnitCatalog.TryNormalize("", out prefab));
            Assert.False(SkillSummonUnitCatalog.TryNormalize("   ", out prefab));
            Assert.False(SkillSummonUnitCatalog.TryNormalize("blobelite", out prefab));
            Assert.False(SkillSummonUnitCatalog.TryNormalize("troll", out prefab));
            Assert.False(SkillSummonUnitCatalog.TryNormalize("Charred_Twitcher_Summoned", out prefab));
        }

        [Fact]
        public void AliasAndSource_LookupByCanonicalName()
        {
            Assert.Equal("软泥", SkillSummonUnitCatalog.AliasOf("Blob"));
            Assert.Equal("追寻者", SkillSummonUnitCatalog.AliasOf("Seeker"));
            Assert.Equal("灰烬战士", SkillSummonUnitCatalog.AliasOf("Charred_Melee_Fader"));
            Assert.Equal("灰烬弓手", SkillSummonUnitCatalog.AliasOf("Charred_Archer_Fader"));
            // 别名只认精确名（输入侧请走 TryNormalize）
            Assert.Equal("", SkillSummonUnitCatalog.AliasOf("blob"));
            Assert.Equal("", SkillSummonUnitCatalog.AliasOf(null));
            Assert.Contains("char-top-prefabs.txt:14", SkillSummonUnitCatalog.SourceOf("Blob"));
            Assert.Equal("", SkillSummonUnitCatalog.SourceOf("Troll"));
        }

        // ---------- ④ 值域校验（lint 红 / 运行时回落共用一句）----------

        [Fact]
        public void TryValidate_EmptyIsUnset_Legal()
        {
            string error;
            string hint;
            Assert.True(SkillSummonUnitCatalog.TryValidate("", out error, out hint));
            Assert.Null(error);
            Assert.True(SkillSummonUnitCatalog.TryValidate(null, out error, out hint));
            Assert.True(SkillSummonUnitCatalog.TryValidate("   ", out error, out hint));
        }

        [Fact]
        public void TryValidate_WhitelistedValuesPass()
        {
            string error;
            string hint;
            foreach (string opt in SkillSummonUnitCatalog.ParamOptions)
            {
                Assert.True(SkillSummonUnitCatalog.TryValidate(opt, out error, out hint), "选项「" + opt + "」应通过: " + error);
            }
        }

        [Fact]
        public void TryValidate_BadValueGivesHumanReasonAndHints()
        {
            string error;
            string hint;
            Assert.False(SkillSummonUnitCatalog.TryValidate("troll", out error, out hint));
            Assert.Contains("troll", error);
            Assert.Contains("不在真单位怪池内", error);
            Assert.Contains("共 5 种", hint);
            // 运行时话术带「已回落幻影」的后果交代（绝不静默）
            Assert.Contains("已回落幻影召唤", SkillSummonUnitCatalog.RejectMessage("troll"));
            Assert.Contains("不在真单位怪池内", SkillSummonUnitCatalog.RejectReason("troll"));
        }

        // ---------- ⑤ 与 Boss 安全锁单源一致 ----------

        [Fact]
        public void BossWhitelist_IsGeneratedFromCatalogEntriesPlusBossOnlyExtras()
        {
            // 单源派生（m14 起两处来源）：安全锁 = catalog entries ∪ BossOnlySummonUnitPrefabs。
            // 两侧都由同一生成器派生，手抄/漏接/多接都必须立刻红。
            var fromCatalog = new HashSet<string>(SkillSummonUnitCatalog.PrefabNames, System.StringComparer.Ordinal);
            foreach (string extra in BossMechanicRules.BossOnlySummonUnitPrefabs) fromCatalog.Add(extra);
            var fromBoss = new HashSet<string>(BossMechanicRules.SummonUnitPrefabWhitelist, System.StringComparer.Ordinal);
            Assert.True(fromCatalog.SetEquals(fromBoss),
                "catalog∪Boss独占 与 Boss 白名单不一致：expected=" + string.Join(",", fromCatalog.OrderBy(x => x))
                + " boss=" + string.Join(",", fromBoss.OrderBy(x => x)));
        }

        [Fact]
        public void BossOnlyExtras_DoNotWidenTheWorkshopPool()
        {
            // m14 裁决边界：Boss 独占项只扩安全锁与机制键映射，绝不扩玩家可选面
            // （工坊池 = 编辑器下拉 + 04 lint 值域 + 18 外放 schema 枚举，扩它要另立单）
            Assert.NotEmpty(BossMechanicRules.BossOnlySummonUnitPrefabs);
            foreach (string extra in BossMechanicRules.BossOnlySummonUnitPrefabs)
            {
                Assert.False(SkillSummonUnitCatalog.IsWhitelisted(extra), extra + " 不许进工坊怪池");
                string normalized;
                Assert.False(SkillSummonUnitCatalog.TryNormalize(extra, out normalized), extra + " 不许被归一化命中");
                Assert.DoesNotContain(extra.ToLowerInvariant(), SkillSummonUnitCatalog.ParamOptions);
                Assert.DoesNotContain(extra, SkillSummonUnitCatalog.PrefabNames);
            }
            // 怪池条数锁在现行裁决值 5 只（m13 起手 4 + m14 S03 波另立单扩入 Skeleton）；Boss 独占项不得再扩它
            Assert.Equal(5, SkillSummonUnitCatalog.Count);
        }

        [Fact]
        public void BossWhitelist_StillAllowsOnlyCatalogAndBossOnlyEntries()
        {
            foreach (string prefab in SkillSummonUnitCatalog.PrefabNames)
            {
                Assert.True(BossMechanicRules.IsAllowedSummonUnitPrefab(prefab), prefab + " 必须在安全锁内");
            }
            Assert.False(BossMechanicRules.IsAllowedSummonUnitPrefab("Troll"));
            Assert.False(BossMechanicRules.IsAllowedSummonUnitPrefab("blob"));   // 安全锁区分大小写，输入须先归一化
        }

        [Fact]
        public void SourceLock_BossWhitelistHasNoHandWrittenSecondNameTable()
        {
            // 源码锁：BossMechanicRules 的白名单不再手抄四个名字字面量（只保留 catalog 转发 + 生成器调用）
            string body = System.IO.File.ReadAllText(
                System.IO.Path.Combine(RepoRoot(), "src", "Core", "BossMechanicRules.cs"))
                .Replace("\r\n", "\n");
            Assert.Contains("BuildSummonUnitPrefabWhitelist()", body);
            Assert.Contains("SkillSummonUnitCatalog.Entries", body);
            // 五个字面量只允许出现在 catalog 转发常量行（= SkillSummonUnitCatalog.PrefabXxx）
            Assert.DoesNotContain("= \"Blob\"", body);
            Assert.DoesNotContain("= \"Seeker\"", body);
            Assert.DoesNotContain("= \"Charred_Melee_Fader\"", body);
            Assert.DoesNotContain("= \"Charred_Archer_Fader\"", body);
            Assert.DoesNotContain("= \"Skeleton\"", body);
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
        }
    }
}
