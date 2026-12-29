using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 28 单第 11 项（C38）：**`fall` 从数值键并入 0/1 flag 键集** xUnit 契约。
    ///
    /// 背景（`98b-recheck-c53ef31.md` C38 节）：`fall` 当时登记在数值集（`s_numericParamKeys`），
    /// 于是 `fall=2` / `fall=0.5` 语法层放行，而消费端 `SkillProjectileExtras.Parse` 用
    /// `Math.Abs(v) > 0.0001f` 判「开」—— 任何非 0 值都被当开关打开（口径裂缝）；
    /// 编辑器也把它当数字框走数值回弹，写 `2` 只会得到「不是数字」以外的零反馈。
    ///
    /// 施工前置（工单硬要求，只查不改）：**扫 `data/*.csv` 当前与全历史是否写过 `fall` 非 0/1 值**。
    /// 结论：当前 4 个 CSV 无 `fall=` 键（`passive_skill_defs.csv` 里的 `fall_dmg_reduce_pct` 是另一个键），
    /// `git log --all -p -- data/` 全历史亦零命中 ⇒ 无需迁移口径，直接并入 flag 集。
    /// 本文件把这条结论钉死（`C38_HistoryData_NeverWroteNonFlagFall`），防有人日后拿旧 CSV 反问。
    ///
    /// 本文件锁六件事：
    ///  ① 键族归属：`fall` 属 flag 集、不属数值/枚举/符号键集（四口径互斥不破）；
    ///  ② 语法层：`fall=0` / `fall=1` 放行，`fall=2` / `fall=0.5` / `fall=true` 拒（报错文案与 flag 同口径）；
    ///  ③ lint 红：`fall=2` → `param_value_flag` 红，`fall=1` / 缺省 → 不红；
    ///  ④ 运行时反而**不改**：`Parse` 的宽容解析保持旧行为（0=关、1=开、缺省关），非 0/1 已在语法层被拦；
    ///  ⑤ 编辑器走 flag 回弹而不是数值回弹（源码锁分支先后 + `IsFlagValue` 文案）；
    ///  ⑥ 存量零变化：505 行 CSV + 14 模板不因 `fall` 换族翻面；历史数据从未写过非 0/1 值。
    /// </summary>
    public sealed class SkillFallFlagTests
    {
        // ============================================================================================
        // ① 键族归属
        // ============================================================================================

        [Fact]
        public void C38_Fall_IsFlagKeyNotNumeric()
        {
            Assert.True(SkillParamRules.IsFlagParamKey("fall"));
            Assert.False(SkillParamRules.IsNumericParamKey("fall"));
            Assert.False(SkillParamRules.IsEnumParamKey("fall"));
            Assert.False(SkillParamRules.IsSymbolicDeliveryKey("fall"));
            // 与运行期「0/1 开关」消费者同源（IsDeliveryFlagKey 只是 IsFlagParamKey 的别名入口）
            Assert.True(SkillParamRules.IsDeliveryFlagKey("fall"));

            // 四口径互斥自检不因本次换族而破（返回空 = 没有任何键被两族同时认领）
            Assert.Empty(SkillParamRules.SelfCheck());
        }

        [Fact]
        public void C38_OtherProjectileKeys_KeepTheirFamilies()
        {
            // 换族只动 fall 与 lifetime 两处：同族 07 弹道键仍是数值键（防「顺手把 spawn_height 也搬走」）
            // W2b-7/B9：lifetime 是**有意的第二个例外**——它改收「数值秒 | whileChanneling」，
            // 归「数值或枚举」键族（见 SkillEntityLifetimeTests）；除此之外本组一个都不许动。
            foreach (string key in new[] { "spawn_height", "gravity", "homing", "bounce", "hit_radius", "weapon_scale" })
            {
                Assert.True(SkillParamRules.IsNumericParamKey(key), key + " 应该还是数值键");
                Assert.False(SkillParamRules.IsFlagParamKey(key), key + " 不该被并进 flag 集");
            }

            // B9 反向锁：lifetime 已离开数值集，但**没有**被并进 flag/符号族，仍在 delivery 白名单里
            Assert.False(SkillParamRules.IsNumericParamKey("lifetime"), "lifetime 已改收枚举 token，不能再是数值键");
            Assert.False(SkillParamRules.IsFlagParamKey("lifetime"));
            Assert.False(SkillParamRules.IsSymbolicDeliveryKey("lifetime"));
            Assert.Contains("lifetime", SkillParamRules.DeliveryParamKeys);
        }

        // ============================================================================================
        // ② 语法层：0/1 放行，其它全拒
        // ============================================================================================

        [Fact]
        public void C38_SyntaxLayer_AcceptsZeroOne_RejectsEverythingElse()
        {
            SkillParamMap map;
            string error;

            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25;fall=1", out map, out error), error);
            Assert.Equal("1", map.GetRaw("fall"));

            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25;fall=0", out map, out error), error);
            Assert.Equal("0", map.GetRaw("fall"));

            // 裂缝原貌：这两个值改前都能过（走数值分支），现在按 flag 口径拒
            foreach (string bad in new[] { "2", "0.5", "true", "-1" })
            {
                Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                    "speed=25;fall=" + bad, out map, out error), "fall=" + bad + " 不该被放行");
                Assert.Contains("0 或 1", error);
            }

            // 缺省 = 不写这个键（不是写 0）：两种写法都合法，语义都是「关」
            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25", out map, out error), error);
        }

        // ============================================================================================
        // ③ lint 红（与语法层同口径）
        // ============================================================================================

        [Fact]
        public void C38_Lint_FlagsNonZeroOne_AndPassesZeroOneOrMissing()
        {
            var bad = DefForLint("2");
            var issue = SkillDefV3Lint.LintSingle(bad).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.RParamValueFlag);
            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Equal("delivery_params", issue.Field);
            Assert.Contains("下落模式", issue.Message);
            Assert.Contains("0 或 1", issue.Message);

            // 0 / 1 / 缺省都不许红（缺省 = 不写这个键）
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(DefForLint("1")).Issues,
                i => i.Code == SkillDefV3Lint.RParamValueFlag);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(DefForLint("0")).Issues,
                i => i.Code == SkillDefV3Lint.RParamValueFlag);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(DefForLint(null)).Issues,
                i => i.Code == SkillDefV3Lint.RParamValueFlag);
        }

        // ============================================================================================
        // ④ 运行时消费端：0=关 / 1=开 / 缺省关（宽容解析不动）
        // ============================================================================================

        [Fact]
        public void C38_Runtime_OneIsOpen_ZeroIsOff_DefaultIsOff()
        {
            Assert.True(SkillProjectileExtras.Parse("speed=25;fall=1").Fall);
            Assert.False(SkillProjectileExtras.Parse("speed=25;fall=0").Fall);
            Assert.False(SkillProjectileExtras.Parse("speed=25").Fall);          // 缺省关
            Assert.False(SkillProjectileExtras.Parse("").Fall);

            // 宽容解析**刻意不改**（SkillProjectileExtras.Parse 面向已过校验的原文/历史回流，
            // 不承担值域裁决）：非 0/1 在它眼里仍是「非 0 即开」。
            // 该旧口径由 tests/SkillProjectileParamsTests.cs「fall=2 → Fall=true」钉着；
            // 本项的口径收窄发生在**上游**（语法层 + lint），运行期收到的定义已不可能是非 0/1。
            Assert.True(SkillProjectileExtras.Parse("fall=2").Fall);
        }

        [Fact]
        public void C38_EditorSeedsZero_WhichIsAValidFlagValue()
        {
            // 编辑器落种仍写 "0"（0 = 关 = 旧行为），换族后它依旧合法（不会再被数值框当数字回弹）
            var seeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "projectile");
            Assert.Equal("0", seeds["fall"]);
            Assert.True(SkillParamRules.IsFlagValue(seeds["fall"]));
        }

        // ============================================================================================
        // ⑤ 编辑器回弹分支：fall 走 flag 回弹，不走数值回弹
        //
        // 批 C P3c（撤专家 raw）：原 C38_Editor_ReboundRouteIsTheFlagBranch_SourceLock **退役**——
        // 它锁的宿主是「投送参数字典行的 onEndEdit 回弹链」（BuildDictParamRow），已随旧字典编辑器整簇删除。
        // 撤掉之后 fall 的编辑入口是 meta 行（ForgeControlKind.Toggle ⇒ 开关钮，值只能是 0/1），
        // 不再存在「数值框把 flag 当数字回弹」这条缺陷面；下面这条只保留**词表事实**（fall 永远不是数值键），
        // 这是分词表漂移的哨兵，与编辑器存在与否无关。
        // ============================================================================================

        [Fact]
        public void C38_FallStaysOutOfNumericKeySet()
        {
            Assert.False(SkillParamRules.IsNumericParamKey("fall"), "fall 一旦回到数值集，任何数值框都会把它当数字回弹");
            Assert.True(SkillParamRules.IsFlagParamKey("fall"), "fall 必须是 flag 族键（0/1）");
        }

        // ============================================================================================
        // ⑥ 存量零变化 + 施工前置的历史数据扫描结论
        // ============================================================================================

        [Fact]
        public void C38_BaselineCsvAndTemplates_NoNonFlagFallValue()
        {
            // 505 行 active CSV + 14 模板：没有一行写 fall 非 0/1（当前基线里 fall 只由编辑器落种 "0" 出现）
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);
            foreach (var row in rows)
            {
                AssertFallWithinFlagRange(SkillDefV3Migrator.FromActiveRowV2(row), row.SkillId);
            }
            var archetypes = SkillDefV3TemplateSeeds.BuildArchetypes();
            Assert.Equal(14, archetypes.Count);
            foreach (var template in archetypes)
            {
                if (template.Definition == null) continue;
                AssertFallWithinFlagRange(template.Definition, template.Id);
            }
        }

        [Fact]
        public void C38_HistoryData_NeverWroteNonFlagFall()
        {
            // 施工前置结论（只查不改）：`fall` 这个 **delivery_params 键** 在 data/*.csv 里当前零命中、
            // 全历史（git log --all -p -- data/）亦零命中 —— 唯一含 "fall" 的是被动效果键
            // `fall_dmg_reduce_pct`（坠落减伤，另一个键）。所以并入 flag 集不需要迁移口径。
            // 扫描范围：所有 data/*.csv 的每一行都用同一个 CSV 解析器解析，键名逐字比对。
            string dir = Path.Combine(RepoRoot(), "data");
            string[] files = Directory.GetFiles(dir, "*.csv");
            Assert.True(files.Length >= 4, "data/*.csv 至少 4 个（active/passive/presentation/wuhun）");

            int hits = 0;
            foreach (string file in files)
            {
                string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(file));
                string[] lines = text.Replace("\r\n", "\n").Split('\n');
                string[] header = lines[0].Split('|');
                for (int i = 0; i < header.Length; i++)
                {
                    if (!string.Equals(header[i].Trim(), "delivery_params", StringComparison.Ordinal)) continue;
                    for (int n = 1; n < lines.Length; n++)
                    {
                        string line = lines[n].Trim();
                        if (line.Length == 0) continue;
                        string[] cells = line.Split('|');
                        if (cells.Length <= i) continue;
                        SkillParamMap map;
                        if (!SkillParamSyntax.TryParseParamMap(cells[i], out map, out string _)) continue;
                        if (!map.Has("fall")) continue;
                        hits++;
                        // 若哪天历史真写了非 0/1，这里会红：说明要按迁移口径先落兼容，再谈换族
                        Assert.True(SkillParamRules.IsFlagValue(map.GetRaw("fall")),
                            Path.GetFileName(file) + " 的 delivery_params 出现 fall=" + map.GetRaw("fall") + "（非 0/1）");
                    }
                }
            }
            Assert.Equal(0, hits); // 基线口径：data/*.csv 一处都没写过这个键
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static void AssertFallWithinFlagRange(SkillDefV3 def, string who)
        {
            if (def.DeliveryParams == null || !def.DeliveryParams.ContainsKey("fall")) return;
            Assert.True(SkillParamRules.IsFlagValue(def.DeliveryParams["fall"]),
                who + " 的 fall=" + def.DeliveryParams["fall"] + " 不是 0/1");
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RParamValueFlag);
        }

        private static SkillDefV3 DefForLint(string fallValue)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_28_FALL",
                WuhunId = "W01",
                Name = "下落开关",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Projectile,
            };
            def.TargetParams["radius"] = "5";
            def.DeliveryParams["speed"] = "25";
            if (fallValue != null) def.DeliveryParams["fall"] = fallValue;

            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            def.Payloads.Add(payload);
            return def;
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            string path = Path.Combine(RepoRoot(), "data", "active_skill_defs.csv");
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(text, "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
