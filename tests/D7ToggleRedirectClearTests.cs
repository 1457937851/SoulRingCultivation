using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// D7（`W16_A08a` 工坊领域）**改开关型**的验收锁（2026-12-07，尘拍板：toggle + 持续扣魂，关掉即停转伤）。
    ///
    /// <para><b>本片真正新增的风险面只有一条</b>：伤害重定向档案（<see cref="DamageRedirectRuntime"/> 的
    /// 「我受伤时分给谁」单槽）从「施放即登记、活到退世界」变成「开关期登记、关断即摘」。围绕它有三个必须钉住的点：</para>
    /// <list type="number">
    /// <item><b>摘得对</b>：只摘「本技登记的那份」。单槽语义（后施覆盖先施）下，荆棘领域（to_enemies）
    ///   与工坊领域共用这一槽 —— 无条件清 = 关一个技顺手废掉另一个技。判据单源
    ///   <see cref="DamageRedirectRules.ShouldClearOnToggleOff"/>（值级真值表见本文件第一节）。</item>
    /// <item><b>摘得全</b>：清点必须挂在 **M3 已收口的唯一「开关名下宿主态摘除」口**
    ///   <c>RemoveToggleOwnedState</c> 上 —— 它同时服务手动关断与全部强制退出（到期/资源尽/死亡/换魂/定义消失），
    ///   挂上去自动全覆盖；反之在 <c>ForceExitToggle</c> 里另写一份 ⇒ 必然漏一处（漏了就是「关掉后还在转伤」）。</item>
    /// <item><b>摘得掉</b>：档案必须真的记住「谁登记的」。漏记身份 ⇒ 判据恒不相符 ⇒ 关不掉（幽灵领域）。</item>
    /// </list>
    ///
    /// <para><b>为什么用源码锁而不是行为测试</b>：<see cref="DamageRedirectRuntime"/> 是宿主层（`Player` /
    /// `SoulState` / `UnityEngine`），tests 工程只引用 Core（netstandard2.1，零 Unity）—— 与仓里既有
    /// `SkillToggleWiringTests` / `DamageRedirectLockTests` 同一口径：算术与判定沉到 Core 做值级测试，
    /// 宿主接线用「方法签名 + 调用点文本」钉住（锚点不用行号，行号漂移不会假红）。</para>
    /// </summary>
    public sealed class D7ToggleRedirectClearTests
    {
        // ============================================================================================
        // 一、值级：ShouldClearOnToggleOff 真值表（D7 的唯一新判据）
        // ============================================================================================

        /// <summary>锁①：本技自己登记的档案 ⇒ 关断必须摘（否则关掉还在转伤）。</summary>
        [Fact]
        public void Rule01_OwnProfile_IsCleared()
        {
            Assert.True(DamageRedirectRules.ShouldClearOnToggleOff("W16_A08a", "W16_A08a"));
        }

        /// <summary>
        /// 锁②（本片最易错的一条）：槽里是**别的技**登记的档案 ⇒ 关断不许动。
        /// 现实场景：玩家开着工坊领域，再开荆棘领域（to_enemies）覆盖了单槽 ⇒
        /// 再关工坊领域时若无条件清槽，荆棘领域那份仍然有效的永久重定向被静默抹掉。
        /// </summary>
        [Fact]
        public void Rule02_ForeignProfile_IsKept()
        {
            Assert.False(DamageRedirectRules.ShouldClearOnToggleOff("W12_A09a", "W16_A08a"));
            Assert.False(DamageRedirectRules.ShouldClearOnToggleOff("W12_A09a", "W99_A99a"));
        }

        /// <summary>
        /// 锁③：无主档案（身份为空）= 没人认领 ⇒ 按相符处理（清掉）。
        /// 方向理由：留着的后果是**永不清场**（泄漏），而单槽语义下它迟早被下一次登记覆盖；泄漏 > 误清。
        /// </summary>
        [Fact]
        public void Rule03_AnonymousProfile_IsCleared()
        {
            Assert.True(DamageRedirectRules.ShouldClearOnToggleOff("", "W16_A08a"));
            Assert.True(DamageRedirectRules.ShouldClearOnToggleOff(null, "W16_A08a"));
        }

        /// <summary>锁④：没有「正在关闭的技」（空 id）⇒ 什么都不做（防调用方把参数写反/漏传时误清）。</summary>
        [Fact]
        public void Rule04_NoClosingSkill_ClearsNothing()
        {
            Assert.False(DamageRedirectRules.ShouldClearOnToggleOff("W16_A08a", ""));
            Assert.False(DamageRedirectRules.ShouldClearOnToggleOff("W16_A08a", null));
            Assert.False(DamageRedirectRules.ShouldClearOnToggleOff("", ""));
        }

        /// <summary>
        /// 锁⑤：身份比较是 **Ordinal 全等**，不做前缀/大小写/空白宽容。
        /// 为什么较真：技能 id 只差一个字母就是另一条定义（`A08a` / `A08b` 是同族不同技），
        /// 前缀匹配会让「关 A08a」把 A08b 的档案也摘掉。
        /// </summary>
        [Fact]
        public void Rule05_IdentityMatchIsOrdinalExact()
        {
            Assert.False(DamageRedirectRules.ShouldClearOnToggleOff("W16_A08", "W16_A08a"));     // 前缀不是本技
            Assert.False(DamageRedirectRules.ShouldClearOnToggleOff("W16_A08ab", "W16_A08a"));    // 更长的不是本技
            Assert.False(DamageRedirectRules.ShouldClearOnToggleOff("w16_a08a", "W16_A08a"));     // 大小写不宽容
            Assert.False(DamageRedirectRules.ShouldClearOnToggleOff("W16_A08a ", "W16_A08a"));    // 空白不宽容
            Assert.False(DamageRedirectRules.ShouldClearOnToggleOff("W16_A08b", "W16_A08a"));     // 同族异技
        }

        // ============================================================================================
        // 二、源码锁：清点唯一 + 挂唯一口 + 身份真的写进档案
        // ============================================================================================

        /// <summary>
        /// 锁⑥（摘得全）：全仓 `DamageRedirectRuntime.ClearFor(` **恰 1 处调用**，且落在
        /// `RemoveToggleOwnedState` 体内 —— 那一点同时服务手动关断与 ForceExitToggle（M3 收口，已由
        /// `SkillToggleWiringTests` 钉住调用点恰 2 处），因此自动覆盖 到期/资源尽/死亡/换魂/定义消失 五条强制退出。
        /// </summary>
        [Fact]
        public void SourceLock01_ClearFor_HasExactlyOneCallSite_InsideTheToggleHelper()
        {
            var sites = new List<string>();
            foreach (string file in SourceFiles())
            {
                if (file.EndsWith("DamageRedirectRuntime.cs", StringComparison.Ordinal)) continue;   // 定义处不算调用点
                string text = Norm(file);
                if (text.IndexOf("public static bool ClearFor(", StringComparison.Ordinal) >= 0) continue;
                string[] lines = text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].IndexOf("DamageRedirectRuntime.ClearFor(", StringComparison.Ordinal) >= 0)
                        sites.Add(Path.GetFileName(file) + ":" + (i + 1));
                }
            }
            Assert.True(sites.Count == 1, "ClearFor 调用点必须恰好 1 处（单清点），实际：" + string.Join(" / ", sites));
            Assert.Equal("SkillSystem.cs", sites[0].Split(':')[0]);

            string system = ReadSource("src", "SkillSystem.cs");
            string helper = SourceLockKit.ExtractMethodBodyCode(system, "private static void RemoveToggleOwnedState");
            Assert.Contains("DamageRedirectRuntime.ClearFor(soul, skillId)", helper, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁⑦（摘得对，源码面）：`ClearFor` 体内必须**先判后摘** —— 判据
        /// <see cref="DamageRedirectRules.ShouldClearOnToggleOff"/> 恰 1 次且下标早于 `s_profiles.Remove(`；
        /// 且**禁**在该方法里写 `s_profiles.Clear()`（那是 ClearAll 的全表口径 = 连别人的档案一起抹）。
        /// 变异守护：删掉判据（改成无条件 Remove）⇒ 本锁与锁②同时红。
        /// </summary>
        [Fact]
        public void SourceLock02_ClearFor_GuardsBeforeRemoving_AndNeverClearsTheWholeTable()
        {
            string runtime = ReadSource("src", "DamageRedirectRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(runtime, "public static bool ClearFor(SoulState soul, string skillId)");

            Assert.Equal(1, CountOf(body, "DamageRedirectRules.ShouldClearOnToggleOff("));
            Assert.Equal(1, CountOf(body, "s_profiles.Remove("));
            int guard = body.IndexOf("DamageRedirectRules.ShouldClearOnToggleOff(", StringComparison.Ordinal);
            int remove = body.IndexOf("s_profiles.Remove(", StringComparison.Ordinal);
            Assert.True(guard > 0 && remove > guard, "必须先用判据确认「是本技的档案」再摘（无条件摘 = 关本技顺手废掉荆棘领域）");
            Assert.DoesNotContain("s_profiles.Clear()", body, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁⑧（摘得掉）：`Register` 必须把调用方给的技能身份写进档案（`SkillId = skillId`）。
        /// 变异守护：把赋值删掉/写死空串 ⇒ 判据恒不相符 ⇒ 关断永不摘（幽灵领域），本锁红。
        /// </summary>
        [Fact]
        public void SourceLock03_Register_StoresTheSkillIdentity()
        {
            string runtime = ReadSource("src", "DamageRedirectRuntime.cs");
            // [规格同步 · Stage D] 视觉皮肤需要元素串/魂环年份 ⇒ Register 末尾追加可选参
            // string element = "" / int ringYear = 0；锁的意图（把技能身份写进档案）不变。
            // [规格同步 · 荆棘领域改开关型] 领域载体（persistent_zone）不另建重定向法阵
            // ⇒ Register 末尾再追加可选参 bool spawnAura = true；锁的意图不变。
            string body = SourceLockKit.ExtractMethodBody(
                runtime, "public static void Register(Player player, SoulState soul, RedirectParams redirect, float durationSeconds, float now, string skillId, string element = \"\", int ringYear = 0, bool spawnAura = true)");
            Assert.Equal(1, CountOf(body, "SkillId = skillId"));
        }

        /// <summary>
        /// 锁⑨：登记点把**最终 plan 的技能 id** 传进来（与开关账本同一键源 <c>plan.SkillId</c>）。
        /// 判据只看调用语句本身（到分号为止），不看方法体别处 —— 解析失败那条 WARN 里也有 `ctx.Plan.SkillId`，
        /// 按整段方法体断言会变成假绿。
        /// </summary>
        [Fact]
        public void SourceLock04_RegisterCall_PassesThePlanSkillId()
        {
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            int at = executor.IndexOf("DamageRedirectRuntime.Register(", StringComparison.Ordinal);
            Assert.True(at > 0, "执行器里找不到登记点");
            int semi = executor.IndexOf(';', at);
            Assert.True(semi > at, "登记语句没有以分号收尾");
            string call = executor.Substring(at, semi - at);
            Assert.Contains("ctx.Plan.SkillId", call, StringComparison.Ordinal);
            Assert.Contains("Time.time", call, StringComparison.Ordinal);
            Assert.Contains("duration", call, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁⑩：`ForceExitToggle` 里**不许**出现第二份清点（它必须经 `RemoveToggleOwnedState` 一份走完）。
        /// 与锁⑥合起来 = 「摘除点唯一」；变异守护：在 ForceExitToggle 里补一句 ClearFor ⇒ 锁⑥ 的调用点计数变 2 ⇒ 红。
        /// </summary>
        [Fact]
        public void SourceLock05_ForceExit_HasNoSecondClearSite()
        {
            string system = ReadSource("src", "SkillSystem.cs");
            string force = SourceLockKit.ExtractMethodBodyCode(system, "private static void ForceExitToggle");
            Assert.DoesNotContain("ClearFor", force, StringComparison.Ordinal);
            Assert.Contains("RemoveToggleOwnedState(player, soul, skillId)", force, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁⑪：运行时的「摘档案」结构面只剩三条路，一条都不许再长出来 ——
        /// ① <c>Register</c> 里的覆盖式 Remove（单槽语义）；② <c>ClearFor</c> 的按身份摘；③ <c>ClearAll</c> 的整表清（退世界）。
        /// 多出第四条 = 又有人在别处顺手摘档案（关断路径之外的第二套口径）。
        /// </summary>
        [Fact]
        public void SourceLock06_OnlyThreeRemovalPathsInTheRuntime()
        {
            string runtime = ReadSource("src", "DamageRedirectRuntime.cs");
            Assert.Equal(2, CountOf(runtime, "s_profiles.Remove("));     // Register 覆盖 + ClearFor 按身份摘
            Assert.Equal(1, CountOf(runtime, "s_profiles.Clear()"));      // ClearAll（退世界确定性清场）
        }

        // ============================================================================================
        // 三、数据 ↔ 运行时契约（真源 = 随包内置库，走运行时同一条解析链）
        // ============================================================================================

        /// <summary>
        /// 锁⑫（开=转伤生效的前提）：随包 `W16_A08a` 必须**能存**（零红）且黄码面恰好是预期两枚。
        /// 为什么这条不可省：开关 + redirect 的组合若被语法层/红码拒收，端内表现就是「按了没反应」，
        /// 而形状判据（`SkillBaselineGateTests.F7`）只读字段、不跑 lint ⇒ 两层互不替代。
        /// </summary>
        [Fact]
        public void Data01_ShippedDef_PassesLintWithExpectedYellowOnly()
        {
            SkillDefV3 def = FindShipped("W16_A08a");
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, SkillDefV3Lint.PackagingGateOptions());
            Assert.True(report.CanSave, "W16_A08a 必须零红码（红 = 存不了/端内按不出来）："
                + DumpIssues(report));

            var codes = new List<string>();
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (report.Issues[i].Severity != SkillDefLintSeverity.Yellow) continue;
                codes.Add(report.Issues[i].Code);
            }
            codes.Sort(StringComparer.Ordinal);
            // 片 4a-2 搬库：v4 无 toggle 层（B15：zone 层接管，域活性账本 4c-3 接回）⇒
            // `toggle_unlimited_drain` 在内置库上整码消失（登记见 SkillBaselineGateTests 的分码表），
            // 只剩 redirect 那条设计意图黄。**不是靠调阈值消黄**：判据没动，是承载层换了。
            Assert.Equal(new[]
            {
                SkillDefV3Lint.YRedirectRatioExtreme,      // ratio 0.9 + 自留 0 = 「自己一点不吃」（D7 设计意图，留黄登记）
            }, codes.ToArray());
        }

        /// <summary>
        /// 锁⑬（开关期的档案例外一条）：`delivery_params` 必须为空 ⇒ 投送层 `duration = 0`
        /// ⇒ 档案 `ExpireAt = +∞`。写了 duration 就是给开关加了个**隐藏时限**：时限一到不再转伤，
        /// 但开关账本仍认为「开着」、CD 也在后台流逝 —— 玩家只会觉得「这技莫名没用了」。
        /// </summary>
        [Fact]
        public void Data02_ShippedDef_HasNoHiddenProfileDuration()
        {
            SkillDefV3 def = FindShipped("W16_A08a");
            // 片 4a-2 搬库：开关期承载搬到 zone 层（v4 无 toggle 层）⇒ 投送形态是 persistent_zone，
            // 但 `duration` 仍必须是 **0**（无限域）——这条锁要防的「隐藏时限」在新承载下等价成立。
            Assert.Equal(SkillDelivery.PersistentZone, def.Delivery);
            Assert.NotNull(def.DeliveryParams);
            string duration;
            Assert.True(def.DeliveryParams.TryGetValue("duration", out duration), "zone 层缺 duration 键（缺键=1s 缺省，等于给开关加隐藏时限）");
            Assert.Equal("0", duration);   // ⇒ DeliveryPlan.Duration = 0 ⇒ 档案永久
        }

        /// <summary>锁⑭：开关块只走「零新机制」那三格 —— enabled / drain 2 / max_duration 0，其余全缺省。</summary>
        [Fact]
        public void Data03_ShippedDef_ToggleUsesZeroNewMechanics()
        {
            SkillDefV3 def = FindShipped("W16_A08a");
            // 片 4a-2 搬库：v4 没有 toggle 块，开关语义由 zone 层三键承载——
            //   toggle_origin=1（域活性判别，4c-3 接回）/ drain_spirit_pct=0.6（= 2/s ÷ 327.5 折算，规格 §8 表）
            //   / duration=0（不设时限）。其余开关字段（off_cd_ratio/min_on/off_payloads/drain_resource）
            //   在 v4 无对应承载 ⇒ 随 toggle 层一并消失（B15 过渡登记，4c-3 用域活性账本 + 关域清场接回）。
            Assert.Null(def.Toggle);
            string origin;
            Assert.True(def.DeliveryParams.TryGetValue(SkillParamRules.ToggleOriginParamKey, out origin) && origin == "1",
                "缺 toggle_origin=1（域活性账本判别依据，4c-3）");
            // [规格同步 · 2026-12-26 恢复持续扣魂] 恢复 toggle.drain_per_sec=2 ⇒ 落 drain_spirit_pct=0.6
            Assert.Equal("0.6", def.DeliveryParams["drain_spirit_pct"]);
            string duration;
            Assert.Equal("0", def.DeliveryParams.TryGetValue("duration", out duration) ? duration : null);
            // [规格同步 · 2026-12-26 击杀节奏重设] Step1 回填：cost_spirit 1→15 / cd 1→10
            Assert.Equal(15f, def.CostSpirit);
            Assert.Equal(10f, def.Cd);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefV3 FindShipped(string skillId)
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i] != null && string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("随包内置库里找不到 " + skillId);
            return null;
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "随包内置技能库必须可整份载入，实际 status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string DumpIssues(SkillDefLintReport report)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < report.Issues.Count; i++)
            {
                sb.Append("\n  - [").Append(report.Issues[i].Severity).Append("] ").Append(report.Issues[i].Code)
                  .Append("：").Append(report.Issues[i].Message);
            }
            return sb.ToString();
        }

        private static IEnumerable<string> SourceFiles()
        {
            string root = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                if (file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
                yield return file;
            }
        }

        private static string Norm(string path)
        {
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return Norm(path);
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }
    }
}
