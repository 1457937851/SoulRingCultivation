using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 退役批 R4b · **用户自定义库拒收门**契约（<see cref="SkillLegacyRejectRules"/> + `SkillForgeLibraryFile.TryLoad`）。
    /// <para>为什么要这门：R1–R4a 真删语法后，**上一版写的**用户库可能还挂着已删键值。删的是枚举值时
    /// `SkillForgeLibraryCodec.TryParse` 会整库断（旧行为 = 整库 .bak + 空库 ⇒ 玩家所有自定义技能一次性消失）；
    /// 删的是参数键时则到编译/lint 才红。本门把两种情况都变成**逐定义拒收**（坏定义挑出 + 中文原因，其余照常用）。</para>
    /// <para>灾难红线（本类也是它的锁）：**codec 本体绝不能加门**。golden oracle 的对照组
    /// `ForgeGoldenEquivalenceTests.LoadV3Library` 直读 codec，冻结件 `da5f5dc8` 里还有整套 legacy 键值与
    /// 4 个退役 handler 值——给 codec 加门就是冻结件整库拒收、golden 全红。</para>
    /// </summary>
    public sealed class SkillLegacyRejectRulesTests : IDisposable
    {
        private static readonly Encoding s_utf8 = new UTF8Encoding(false);
        private readonly string _dir;
        private readonly string _path;

        public SkillLegacyRejectRulesTests()
        {
            _dir = Path.Combine(Path.GetTempPath(), "douluo_reject_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _path = Path.Combine(_dir, "com.douluodalu.skillforge.json");
        }

        public void Dispose()
        {
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch (Exception) { }
        }

        // ---------------------------------------------------------------- 夹具

        /// <summary>一条合法用户定义（def_version 取用户库现行值 3，见 SkillDefV3Migrator.CurrentDefVersion）。</summary>
        private static SkillDefV3 GoodDef(string id)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = id,
                Name = "测试技",
                DefVersion = SkillDefV3Migrator.CurrentDefVersion
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1";
            return def;
        }

        /// <summary>把一条定义序列化成库里的单条原文（便于做「原文注入已删值」的旧库模拟）。</summary>
        private static string DefJson(SkillDefV3 def)
        {
            return SkillDefV3Json.Serialize(def);
        }

        private static string Library(params string[] defsJson)
        {
            var sb = new StringBuilder("{\"skills\":[");
            for (int i = 0; i < defsJson.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(defsJson[i]);
            }
            sb.Append("],\"version\":").Append(SkillForgeLibraryCodec.CurrentVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('}');
            return sb.ToString();
        }

        private List<SkillDefV3> Load(out List<SkillLegacyRejectRules.SkillLegacyRejection> rejected, out bool ok, out string error)
        {
            List<SkillDefV3> defs;
            ok = SkillForgeLibraryFile.TryLoad(_path, s_utf8, out defs, out error, out rejected);
            return defs;
        }

        // ---------------------------------------------------------------- ① 退役枚举值（旧版整库断的那类）

        [Fact]
        public void UserLibrary_RetiredDeliveryValue_RejectedPerDef_OthersSurvive()
        {
            string oldDef = DefJson(GoodDef("CUST_OLD")).Replace("\"delivery\":\"instant\"", "\"delivery\":\"multi_hit\"");
            Assert.Contains("multi_hit", oldDef); // 夹具自检：注入确实生效
            File.WriteAllText(_path, Library(oldDef, DefJson(GoodDef("CUST_FINE"))), s_utf8);

            List<SkillLegacyRejectRules.SkillLegacyRejection> rejected;
            bool ok;
            string error;
            List<SkillDefV3> defs = Load(out rejected, out ok, out error);

            Assert.True(ok, error);                       // 整个库不再被一条旧定义拖死
            Assert.Single(defs);                          // 好定义照常用
            Assert.Equal("CUST_FINE", defs[0].SkillId);
            SkillLegacyRejectRules.SkillLegacyRejection one = Assert.Single(rejected);
            Assert.Equal("CUST_OLD", one.SkillId);        // 归因到具体 skill_id（从原文读出来）
            Assert.Equal(SkillLegacyRejectRules.SkillLegacyRejectKind.RetiredDeliveryValue, one.Kind);
            Assert.Equal("multi_hit", one.Detail);
            Assert.Contains(SkillLegacyRejectRules.TextRejected, one.Describe());
            // 文件没坏 ⇒ 不许留 .bak（那是「损坏抢救」的语义，混用会让玩家误判）
            Assert.False(File.Exists(_path + ".bak"));
        }

        [Fact]
        public void UserLibrary_RetiredHandlerValues_AllFour_RejectedPerDef()
        {
            var oldDefs = new List<string>();
            for (int i = 0; i < SkillLegacyRejectRules.RetiredHandlerValues.Count; i++)
            {
                string json = DefJson(GoodDef("CUST_H" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                    .Replace("\"special_handler\":\"\"", "\"special_handler\":\"" + SkillLegacyRejectRules.RetiredHandlerValues[i] + "\"");
                Assert.Contains(SkillLegacyRejectRules.RetiredHandlerValues[i], json);
                oldDefs.Add(json);
            }
            File.WriteAllText(_path, Library(oldDefs.ToArray()), s_utf8);

            List<SkillLegacyRejectRules.SkillLegacyRejection> rejected;
            bool ok;
            string error;
            List<SkillDefV3> defs = Load(out rejected, out ok, out error);

            Assert.True(ok, error);
            Assert.Empty(defs);
            Assert.Equal(4, rejected.Count);
            for (int i = 0; i < rejected.Count; i++)
            {
                Assert.Equal(SkillLegacyRejectRules.SkillLegacyRejectKind.RetiredHandlerValue, rejected[i].Kind);
            }
        }

        [Fact]
        public void UserLibrary_UnparsableDef_IsRejectedNotFatal()
        {
            // 结构能读、单条读不出来（既不是退役值也不是坏 JSON 结构）：逐条拒收 + 通用原因兜底
            File.WriteAllText(_path, Library("{\"skill_id\":\"CUST_BROKEN\",\"delivery\":\"no_such_delivery\"}",
                                             DefJson(GoodDef("CUST_FINE"))), s_utf8);

            List<SkillLegacyRejectRules.SkillLegacyRejection> rejected;
            bool ok;
            string error;
            List<SkillDefV3> defs = Load(out rejected, out ok, out error);

            Assert.True(ok, error);
            Assert.Single(defs);
            Assert.Equal("CUST_FINE", defs[0].SkillId);
            Assert.Equal(SkillLegacyRejectRules.SkillLegacyRejectKind.Unparsable, Assert.Single(rejected).Kind);
        }

        // ---------------------------------------------------------------- ② 已删参数键（解析能过、编译才红的那类）

        [Fact]
        public void UserLibrary_RetiredDeliveryParamKey_Rejected()
        {
            SkillDefV3 old = GoodDef("CUST_KEY");
            old.DeliveryParams["spread_deg"] = "35";
            File.WriteAllText(_path, Library(DefJson(old), DefJson(GoodDef("CUST_FINE"))), s_utf8);

            List<SkillLegacyRejectRules.SkillLegacyRejection> rejected;
            bool ok;
            string error;
            List<SkillDefV3> defs = Load(out rejected, out ok, out error);

            Assert.True(ok, error);
            Assert.Single(defs);
            SkillLegacyRejectRules.SkillLegacyRejection one = Assert.Single(rejected);
            Assert.Equal("CUST_KEY", one.SkillId);
            Assert.Equal(SkillLegacyRejectRules.SkillLegacyRejectKind.RetiredParamKey, one.Kind);
            Assert.Equal("spread_deg", one.Detail);
        }

        [Fact]
        public void UserLibrary_RetiredPayloadParamKey_Rejected()
        {
            SkillDefV3 old = GoodDef("CUST_PAYLOADKEY");
            old.Payloads[0].Params["hits"] = "3";
            File.WriteAllText(_path, Library(DefJson(old)), s_utf8);

            List<SkillLegacyRejectRules.SkillLegacyRejection> rejected;
            bool ok;
            string error;
            List<SkillDefV3> defs = Load(out rejected, out ok, out error);

            Assert.True(ok, error);
            Assert.Empty(defs);
            Assert.Equal("hits", Assert.Single(rejected).Detail);
        }

        // ---------------------------------------------------------------- ③ 不许误伤：用户库现行 def_version

        [Fact]
        public void UserLibrary_CurrentDefVersionThree_IsAccepted()
        {
            // **本门的头号误伤靶**：用户库定义由工坊面板写盘，def_version = SkillDefV3Migrator.CurrentDefVersion（3），
            // 不是五层模型的 4。若照搬「def_version < 4 一律拒收」，玩家**全部**自定义技能会被这条门清掉。
            Assert.Equal(3, SkillDefV3Migrator.CurrentDefVersion);
            File.WriteAllText(_path, Library(DefJson(GoodDef("CUST_V3"))), s_utf8);

            List<SkillLegacyRejectRules.SkillLegacyRejection> rejected;
            bool ok;
            string error;
            List<SkillDefV3> defs = Load(out rejected, out ok, out error);

            Assert.True(ok, error);
            Assert.Single(defs);
            Assert.Empty(rejected);
        }

        // ---------------------------------------------------------------- ④ 结构性损坏仍 fail-closed（旧语义不变）

        [Fact]
        public void StructurallyCorruptLibrary_StillFailsClosed_WithBak()
        {
            string corrupt = "{\"skills\":[{\"broken";
            File.WriteAllText(_path, corrupt, s_utf8);

            List<SkillLegacyRejectRules.SkillLegacyRejection> rejected;
            bool ok;
            string error;
            List<SkillDefV3> defs = Load(out rejected, out ok, out error);

            Assert.False(ok);
            Assert.Null(defs);
            Assert.NotNull(error);
            Assert.True(File.Exists(_path + ".bak"));
            Assert.Equal(corrupt, File.ReadAllText(_path + ".bak", s_utf8));
        }

        [Fact]
        public void LibraryVersionTooNew_StillFailsClosed_WithBak()
        {
            File.WriteAllText(_path, "{\"skills\":[],\"version\":99}", s_utf8);

            List<SkillLegacyRejectRules.SkillLegacyRejection> rejected;
            bool ok;
            string error;
            List<SkillDefV3> defs = Load(out rejected, out ok, out error);

            Assert.False(ok);
            Assert.Null(defs);
            Assert.Contains("高于当前支持版本", error);
            Assert.True(File.Exists(_path + ".bak"));
        }

        // ---------------------------------------------------------------- ⑤ 灾难红线锁：codec 不许接门

        [Fact]
        public void CodecBaselineAndGoldenPaths_DoNotReferenceRejectGate()
        {
            // 拒收门只允许出现在「用户库载入链」两处：SkillForgeLibraryFile（Core）与 SkillForgeLibraryStore（插件层）。
            // codec / 内置库 / golden 三处一旦出现本类名，就是「给冻结件加了门」的前兆（冻结件整库拒收灾难）。
            string root = RepoRoot();
            string[] mustNotReference =
            {
                "src/Core/SkillForgeLibraryCodec.cs",
                "src/Core/SkillBaselineFile.cs",
                "tests/ForgeGoldenEquivalenceTests.cs"
            };
            for (int i = 0; i < mustNotReference.Length; i++)
            {
                string text = File.ReadAllText(Path.Combine(root, mustNotReference[i].Replace('/', Path.DirectorySeparatorChar)), s_utf8);
                Assert.DoesNotContain("SkillLegacyRejectRules.", text); // 判「调用」不判「提名字」
            }

            // 正面：接入点就在用户库文件加载链上（且只有它）
            string fileLayer = File.ReadAllText(Path.Combine(root, "src", "Core", "SkillForgeLibraryFile.cs"), s_utf8);
            Assert.Contains("SkillLegacyRejectRules.TryEvaluate", fileLayer);
        }

        [Fact]
        public void FrozenLibraryThroughCodec_StillParses_WhenHandlersNormalized()
        {
            // 冻结件（字节禁改）直读 codec：把 B5b 那 4 个退役 wire 归一成空串后必须**照旧整库解析成功**。
            // 这条锁证明「拒收门没有落在 codec 上」——门若进了 codec，这里必然整库拒收。
            string root = RepoRoot();
            string path = Path.Combine(root, "dev", "migration", "golden", "skill_baseline_v3_frozen.json");
            Assert.True(File.Exists(path), "找不到冻结件：" + path);
            string json = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            for (int i = 0; i < SkillLegacyRejectRules.RetiredHandlerValues.Count; i++)
            {
                json = json.Replace("\"special_handler\":\"" + SkillLegacyRejectRules.RetiredHandlerValues[i] + "\"",
                                    "\"special_handler\":\"\"");
            }

            List<SkillDefV3> defs;
            string error;
            Assert.True(SkillForgeLibraryCodec.TryParse(json, out defs, out error), error);
            Assert.Equal(1082, defs.Count);
        }

        // ---------------------------------------------------------------- ⑥ 汇总文案（一次诊断）

        [Fact]
        public void DescribeSummary_GroupsByKind_AndNamesFirstSample()
        {
            var rejected = new List<SkillLegacyRejectRules.SkillLegacyRejection>
            {
                new SkillLegacyRejectRules.SkillLegacyRejection
                {
                    SkillId = "CUST_A", Kind = SkillLegacyRejectRules.SkillLegacyRejectKind.RetiredDeliveryValue, Detail = "multi_hit"
                },
                new SkillLegacyRejectRules.SkillLegacyRejection
                {
                    SkillId = "CUST_B", Kind = SkillLegacyRejectRules.SkillLegacyRejectKind.RetiredParamKey, Detail = "spread_deg"
                }
            };

            string summary = SkillLegacyRejectRules.DescribeSummary(rejected, 5);
            Assert.NotNull(summary);
            Assert.Contains("2 条", summary);
            Assert.Contains("其余 5 条照常可用", summary);
            Assert.Contains("CUST_A", summary);
            Assert.Contains("退役投送形态 1 条", summary);
            Assert.Contains("已删参数键 1 条", summary);
            Assert.Null(SkillLegacyRejectRules.DescribeSummary(new List<SkillLegacyRejectRules.SkillLegacyRejection>(), 3));
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
