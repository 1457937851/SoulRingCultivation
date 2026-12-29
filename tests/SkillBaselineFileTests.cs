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
    /// 全面工坊化 · 波 0 · S1a：内置技能库文件（Core 只读层）契约用例 A1–A5。
    /// 覆盖：真实随包占位可解析、版本高于当前拒收、文件缺失与损坏的**文件级三态**（不抛/不写 `.bak`）、
    /// 序列化往返幂等。规格 full-forge-wave0-spec.md §9.1 A 组。
    /// </summary>
    public sealed class SkillBaselineFileTests
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        // A1：随包内置库必须整份合法——W19-W21 落库波起随包内容 = 506 条真实定义
        // （121 器武魂 + 252 兽技 + 72 条 W11-W18 批 + 10 条 W22 灵肴鼎主动技 + 51 条 W19-W21 双手三件套）；
        // 被动入池波 S4 后 = 515 条（+9 条 W22 被动）；被动 504 批 B 片后 = **1010** 条（+495 条 CSV 被动）。
        [Fact]
        public void Builtin_EmptyPlaceholder_ParsesZeroDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);

            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);

            Assert.True(result.Ok, "随包占位必须视为载入成功（空库也是合法设计态），实际 status=" + result.Status + " error=" + result.Error);
            Assert.Equal(SkillBaselineLoadStatus.Loaded, result.Status);
            Assert.NotNull(result.Defs);
            // 【兽落库单 C 翻牌 2026-12-06】121 条器武魂 → 373 条（121 + 252 条兽技，B01–B28 每只 9 条）。
            // 兽落库与 feat/beast-retire 的兽 28 武魂运行时退役**必须同批合入**：只退役不落库 ⇒ 真身空靶。
            // 【W11-W18 落库波翻牌 2026-12-07】373 → 445 条（+72：69 条 W 系 + 3 条共享；见 SkillCastCapabilityRulesTests 快照）。
            // 【W22 落库波翻牌 2026-12-07】445 → 455 条（+10：W22_A01a..W22_A10a 十条主动技；内置库自此首次出现
            // `special_handler=conjure_food`，以往只在 CSV 旧行里存在——端内造食路径归 W4 回归）。
            // 【W19-W21 落库波翻牌 2026-12-07】455 → 506 条（+51：W19 19 条 / W20 16 条 / W21 16 条双手三件套，
            // 照抄 W01/W02/W03 单手池改 id + `dmg_scale` ×1.15。**W20 的战吼不落本地副本**：它仍只存在于共享定义
            // `SHARED_WARCRY`，本波只把 W20 追加进 `shared_for`（[W02,W05] → [W02,W05,W20]）⇒ 技能面 52 之数不是
            // 52 条本地定义，条数口径与「迁移单 B 裁掉 W02_A06a 副本」的既有惯例一致）。
            // 【被动入池波 S4 翻牌 2026-12-07】506 → **515** 条（+9：`W22_P01a`..`W22_P09a`，W22 灵肴鼎的 9 条被动）。
            // 这是内置库**首次出现 `type=passive`**（此前 506 条全 active，实测 Counter）。同批把 CSV 旧行 `W22_P01`..`W22_P09`
            // 做**池侧**退役（`SkillBaselineRetirementRules.RetiredPassiveSkillIds`，行表与显示一律保留）⇒
            // W22 抽签池净量持平：10 主动 + 9 被动 = 19（S4 前 = 10 库内主动 + 9 CSV 被动，也是 19）。
            // 9 条均 `def_version=2`（S1 硬约束：写了 passive_effects ⇒ def_version ≥ 2）。
            // 【被动 504 批 · B 片翻牌 2026-12-07】515 → **1010** 条（+495）。CSV `passive_skill_defs.csv` 504 行
            // 被动里，`W22_P01..P09` 的 9 条已由 S4 落库，余 495 条本批以 `原 id + "a"` 落库 ⇒ 被动子集 9 + 495 = 504 条，
            // 主动 506 条一位未动（`HookDurationRulesTests` 的编译域仍 = 506）。同批把 CSV 504 行被动**全量池侧退役**
            // （`SkillBaselineRetirementRules.RetiredPassiveSkillIds`，口径不变：只断池，行表与显示一律保留）。
            Assert.Equal(1562, result.Defs.Count);
            // 片 4a-2 搬库：随包库已换成 v4（声明 version=2），读侧经适配器还原成同一套 1082 条 v3 形状。
            Assert.Equal(2, result.Version);
            Assert.True(result.Version <= SkillBaselineFile.CurrentVersion,
                "随包声明版本 " + result.Version + " 高于当前支持版本 " + SkillBaselineFile.CurrentVersion);
            Assert.Equal("", result.Error);

            // ----------------------------------------------------------------------------------------
            // S5b 折入：规格 §9.1 F 组 F1（`Builtin_ParsesAndVersionOk`）——结构 / version / skills 数组。
            // 为什么不单独立例：空占位下 F1 就是 A1 的强化版（规格原话），单开一条等于同一件事数两遍，
            // 而波 0 的用例总数要精确落在 +40（⇒ 12292/12289/3）⇒ F1 折进本用例，不新增用例名、不占计数。
            // 下面六条断言都是**满库也成立**的规范形约束（迁移单填 121 条后不需要改这里）。
            // 【迁移单 B 裁决 2026-12-06】原尾部的「磁盘字节 == 规范序列化」自证已删：内置库按 A 单
            // §2.7 有意保持草案最小键形态（85/121 条非全 68 键），而 `Serialize` 无条件写全 68 键，
            // 两者必不相等；规范形由 A5 的 `Serialize∘TryParse` 幂等承担，不在文件层重复要求。
            // ----------------------------------------------------------------------------------------
            Assert.Equal(SkillBaselineFile.CurrentVersion, result.Version); // 占位必须声明「当前」版本，而不是「<= 当前」就够

            byte[] rawBytes = File.ReadAllBytes(path);
            Assert.False(rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF,
                "随包内置库必须是 UTF-8 无 BOM（BOM 会多出三字节，Gate e 与联机指纹都是按字节算的）");
            string raw = Utf8NoBom.GetString(rawBytes);
            Assert.DoesNotContain("\r", raw);
            Assert.DoesNotContain("\n", raw);          // 单行规范形：换行差异会直接改指纹
            Assert.StartsWith("{\"skills\":[", raw); // 顶层键序固定 skills → version（codec 规范形，禁手排）
            Assert.Contains("],\"version\":", raw);   // skills 必须是数组且紧跟 version：顺序反了就是第二套方言
            Assert.EndsWith("\"version\":" + SkillBaselineFile.CurrentVersion + "}", raw);

            // ----------------------------------------------------------------------------------------
            // 【W19-W21 落库波 2026-12-07】共享引用扩展的执行面（本波唯一“不落本地副本”的数据改动）。
            // W20 的「战吼」不入库本地副本，它只靠 `SHARED_WARCRY.shared_for` 展开进 W20 抽签池
            // （`SkillCatalog.EntriesForWuhun` 副本写宿主 wuhun_id）。因此这条数据改动**必须自己带锁**：
            // 否则将来谁把 W20 从数组里删了 / 或少了逗号，全库无一门红——F 组只校「引用项 ∈ wuhun.csv」，
            // 不校「哪个武魂应该在列表里」。本片由此将那一条数据契约变成可执行的断言（不加新用例、不改总数）。
            // ----------------------------------------------------------------------------------------
            SkillDefV3 warcry = null;
            for (int i = 0; i < result.Defs.Count; i++)
            {
                if (string.Equals(result.Defs[i].SkillId, "SHARED_WARCRY", StringComparison.Ordinal)) { warcry = result.Defs[i]; break; }
            }
            Assert.NotNull(warcry);
            Assert.Equal(new[] { "W02", "W05", "W20" }, warcry.SharedFor);
            Assert.Equal("shared", warcry.WuhunId);   // 哨兵身份不变（落槽/倍率随宿主继承）
            Assert.Equal(0f, warcry.DmgScale);        // 纯 debuff/buff 技：×1.15 仍是 0 ⇒ 共享给 W20 与给 W02 逐位相同
        }

        // A2：版本高于当前 ⇒ 整份拒收，且错误文案必须带出具体版本号（否则玩家只看到「加载失败」无从排查）。
        [Fact]
        public void Builtin_VersionAboveCurrent_Rejected()
        {
            string json = "{\"skills\":[],\"version\":" + (SkillBaselineFile.CurrentVersion + 1) + "}";

            List<SkillDefV3> defs;
            string error;
            Assert.False(SkillBaselineFile.TryParse(json, out defs, out error));
            Assert.Null(defs);
            Assert.False(string.IsNullOrEmpty(error));
            Assert.Contains("版本", error);
            Assert.Contains((SkillBaselineFile.CurrentVersion + 1).ToString(), error);
        }

        // A3：文件缺失 = 明确的 Missing 状态 + 空库（不抛、不写盘），调用方据此走「纯 CSV + 用户库」降级。
        [Fact]
        public void Builtin_MissingFile_ReturnsEmptyWithStatus()
        {
            string dir = NewTempDir();
            try
            {
                string path = Path.Combine(dir, CoreTableCatalog.BuiltinLibraryFiles[0]);
                Assert.False(File.Exists(path));

                SkillBaselineLoadResult result = SkillBaselineFile.Load(path);

                Assert.Equal(SkillBaselineLoadStatus.Missing, result.Status);
                Assert.False(result.Ok);
                Assert.NotNull(result.Defs);
                Assert.Empty(result.Defs);
                Assert.Equal(0, result.Version);
                Assert.False(string.IsNullOrEmpty(result.Error));
                Assert.Equal(path, result.Path);
                Assert.Empty(Directory.GetFiles(dir)); // 缺失路径不得被「顺手建」出任何文件

                // 空路径（DataPaths 未解析出目录）同样归 Missing，不抛。
                SkillBaselineLoadResult emptyPath = SkillBaselineFile.Load("");
                Assert.Equal(SkillBaselineLoadStatus.Missing, emptyPath.Status);
                Assert.NotNull(emptyPath.Defs);
                Assert.Empty(emptyPath.Defs);
            }
            finally
            {
                SafeDeleteDir(dir);
            }
        }

        // A4：坏 JSON = Invalid 状态 + 一份 `.bak` 都不写（内置库只读，禁止照抄用户库的自愈备份策略）。
        [Fact]
        public void Builtin_ParseFailure_NoBakWritten()
        {
            string dir = NewTempDir();
            try
            {
                string path = Path.Combine(dir, CoreTableCatalog.BuiltinLibraryFiles[0]);
                File.WriteAllText(path, "{\"skills\":[{\"skill_id\":", Utf8NoBom);
                var filesBefore = Directory.GetFiles(dir).Length;
                var baksBefore = Directory.GetFiles(dir, "*.bak").Length;

                SkillBaselineLoadResult result = SkillBaselineFile.Load(path);

                Assert.Equal(SkillBaselineLoadStatus.Invalid, result.Status);
                Assert.False(result.Ok);
                Assert.NotNull(result.Defs);
                Assert.Empty(result.Defs);
                Assert.False(string.IsNullOrEmpty(result.Error));
                int filesAfter = Directory.GetFiles(dir).Length;
                int baksAfter = Directory.GetFiles(dir, "*.bak").Length;
                Assert.Equal(filesBefore, filesAfter);
                Assert.Equal(baksBefore, baksAfter);
                Assert.Empty(Directory.GetFiles(dir, "*.bak"));

                // 与 Load 同源的纯字符串入口也必须拒收（防止两条入口口径分叉）。
                List<SkillDefV3> defs;
                string error;
                Assert.False(SkillBaselineFile.TryParse(File.ReadAllText(path, Utf8NoBom), out defs, out error));
                Assert.False(string.IsNullOrEmpty(error));
            }
            finally
            {
                SafeDeleteDir(dir);
            }
        }

        // A5：Serialize ∘ TryParse 幂等——同一份定义表序列化后解析再序列化，逐字节不变。
        // 【迁移单 B 裁决 2026-12-06】原「随包 == 空库规范形」比较已删（121 条入库后必假）；
        // 规范形由本用例的往返幂等承担，不再对随包文件做全库序列化比对。
        //
        // 【片 4a-2 搬库口径澄清】版本号自本片起不再只是「上限」而是**形状判别键**：
        //   version ≥ 2 = 五层模型（v4）库，内置库边界走适配器；v3 形状的库仍由
        //   `SkillForgeLibraryCodec` 读（用户库轨，本轮读侧一行未动）。
        //   同理：这个往返用例锁的是**用户库方言**（v3 形状），所以两跳跃都走 codec；
        //   第二条断言反向把「v3 形状 + version=2 不得冒充内置库」钉死（防两份方言静默互吃）。
        [Fact]
        public void Builtin_RoundTrip_Stable()
        {
            var defs = new List<SkillDefV3>
            {
                new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "W01_A01a", WuhunId = "W01", Name = "蓝银缠绕", School = "控制", Cd = 6f },
                new SkillDefV3 { Kind = SkillDefKind.Passive, SkillId = "W01_P01a", WuhunId = "W01", Name = "蓝银之体", School = "控制" }
            };

            string once = SkillBaselineFile.Serialize(defs);
            List<SkillDefV3> parsed;
            string error;
            Assert.True(SkillForgeLibraryCodec.TryParse(once, out parsed, out error), error);
            Assert.Equal(2, parsed.Count);

            string twice = SkillForgeLibraryCodec.Serialize(parsed);
            Assert.Equal(once, twice);

            List<SkillDefV3> parsedAgain;
            Assert.True(SkillForgeLibraryCodec.TryParse(twice, out parsedAgain, out error), error);
            Assert.Equal(twice, SkillForgeLibraryCodec.Serialize(parsedAgain));

            // 方言互不冒充：v3 形状 + version=2 的文件进内置库边界 ⇒ 被适配器判「不是五层模型库」。
            List<SkillDefV3> asBuiltin;
            string builtinError;
            Assert.False(SkillBaselineFile.TryParse(once, out asBuiltin, out builtinError));
            Assert.Contains("五层模型", builtinError);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static string NewTempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dd-ffw0-s1a-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void SafeDeleteDir(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            Directory.Delete(dir, true);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
