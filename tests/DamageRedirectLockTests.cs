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
    /// C 波 · S4 · C3（伤害重定向）**宿主面源码锁**（规格 §3.6 的 ①–④ 与 §3.3-4/5/6、§3.8-R1）。
    ///
    /// <para>为什么必须锁：本片的四个高风险点全在 <c>src/*.cs</c>（宿主），tests 不引用宿主工程 ⇒
    /// 只能用文本断言把它们钉住：</para>
    /// <list type="number">
    /// <item>**消费点唯一 + 顺序是命门**：`TryRedirect(` 调用点恰 1 处，且行号早于
    ///   `AllyDamageShareRuntime.TryRedirectIncomingDamage`（改到后面 ⇒ 生命链接会按「已缩小的伤害」再分一次）。</item>
    /// <item>**建筑扣血入口唯一**：`ApplyToBuilding(` 定义恰 1 处（构造建筑 `HitData` 的唯一地方）。</item>
    /// <item>**造伤门唯一**：`DamageEach` 内 `SkillHitScope.Enter()` 恰 1 处（漏了 = 反伤被平砍压制窗吃掉）。</item>
    /// <item>**登记点唯一**：`DamageRedirectRuntime.Register(` 调用点恰 1 处（执行器的 `case` 分支）。</item>
    /// </list>
    ///
    /// <para>锁的锚点一律用**方法签名 + 调用点文本**（不用行号硬编码），行号漂移不会假红，但语义漂移一定会红。</para>
    /// </summary>
    public sealed class DamageRedirectLockTests
    {
        // ============================================================================================
        // 一、消费点唯一 + 顺序（规格 §3.3-4，顺序是命门）
        // ============================================================================================

        /// <summary>
        /// 锁①：全仓只有 1 处调 `DamageRedirectRuntime.TryRedirect(`，且在 `CombatPatches.cs` 里
        /// **行号早于** `AllyDamageShareRuntime.TryRedirectIncomingDamage(`。
        /// </summary>
        [Fact]
        public void SourceLock01_TryRedirect_IsCalledOnce_AndBeforeAllyShare()
        {
            var sites = new List<string>();
            foreach (string file in SourceFiles())
            {
                string text = Norm(file);
                string[] lines = text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].IndexOf("DamageRedirectRuntime.TryRedirect(", StringComparison.Ordinal) >= 0)
                    {
                        sites.Add(Path.GetFileName(file) + ":" + (i + 1));
                    }
                }
            }

            Assert.True(sites.Count == 1,
                "DamageRedirectRuntime.TryRedirect 必须恰好 1 处调用（单消费点），实际：" + string.Join(" / ", sites));
            Assert.Equal("CombatPatches.cs", sites[0].Split(':')[0]);

            string combat = ReadSource("src", "CombatPatches.cs");
            int redirectAt = combat.IndexOf("DamageRedirectRuntime.TryRedirect(", StringComparison.Ordinal);
            int allyAt = combat.IndexOf("AllyDamageShareRuntime.TryRedirectIncomingDamage(", StringComparison.Ordinal);
            Assert.True(redirectAt > 0, "CombatPatches 里找不到重定向调用点");
            Assert.True(allyAt > 0, "CombatPatches 里找不到生命链接调用点");
            Assert.True(redirectAt < allyAt,
                "重定向必须排在生命链接分摊**之前**（规格 §3.3-4：否则链接会按已缩小的伤害再分一次）");
        }

        /// <summary>
        /// 锁①-b：调用点必须排在「次数核销」之后（规格顺序表的上一格）。
        /// 放到核销之前的话，`damage_taken_pct` 的最后一条次数会先被扣掉、本次减伤吃不到（同 M5 的变异口径）。
        /// </summary>
        [Fact]
        public void SourceLock01b_TryRedirect_IsAfterChargeConsumption()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            int consumeAt = combat.IndexOf("SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.DamageTakenPct,", StringComparison.Ordinal);
            int redirectAt = combat.IndexOf("DamageRedirectRuntime.TryRedirect(", StringComparison.Ordinal);
            Assert.True(consumeAt > 0, "找不到 DamageTakenPct 核销点");
            Assert.True(redirectAt > consumeAt, "重定向必须排在受击次数核销之后（与护盾/次数同一条顺序表）");
        }

        // ============================================================================================
        // 二、建筑扣血入口唯一（规格 §3.3-6：构造 HitData 的唯一处）
        // ============================================================================================

        [Fact]
        public void SourceLock02_ApplyToBuilding_IsDefinedExactlyOnce()
        {
            var defs = new List<string>();
            foreach (string file in SourceFiles())
            {
                string text = Norm(file);
                string[] lines = text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].IndexOf("public static int ApplyToBuilding(", StringComparison.Ordinal) >= 0)
                    {
                        defs.Add(Path.GetFileName(file) + ":" + (i + 1));
                    }
                }
            }
            Assert.True(defs.Count == 1, "ApplyToBuilding 定义必须恰好 1 处，实际：" + string.Join(" / ", defs));
            Assert.Equal("DamageRedirectRuntime.cs", defs[0].Split(':')[0]);
        }

        /// <summary>
        /// 锁②-b：`WearNTear.Damage(` 的调用点恰 1 处，且在 `ApplyToBuilding` 里
        /// （建筑扣血入口不许散落成第二处「另算耐久」）。
        /// </summary>
        [Fact]
        public void SourceLock02b_WearNTearDamage_OnlyInsideApplyToBuilding()
        {
            string runtime = ReadSource("src", "DamageRedirectRuntime.cs");
            // 只看**调用点**（`wnt.Damage(hit);`）——类注释里引用的 `WearNTear.Damage(hit)` 不算调用
            Assert.Equal(1, CountOf(runtime, "wnt.Damage(hit)"));

            string body = SourceLockKit.ExtractMethodBody(runtime, "public static int ApplyToBuilding(WearNTear wnt, float damage)");
            Assert.Contains("wnt.Damage(hit)", body);
        }

        // ============================================================================================
        // 三、造伤门唯一（规格 §3.8-R1 递归防护 + 禁第二份伤害公式）
        // ============================================================================================

        [Fact]
        public void SourceLock03_DamageEach_HasExactlyOneSkillHitScope()
        {
            string helpers = ReadSource("src", "SkillCombatHelpers.cs");
            string body = SourceLockKit.ExtractMethodBody(
                helpers, "public static int DamageEach(Player player, IReadOnlyList<Character> targets, SkillDamageResult perTargetDmg, bool stagger)");

            Assert.Equal(1, CountOf(body, "SkillHitScope.Enter()"));
            // 禁第二份伤害公式：逐目标只准走唯一造伤器
            Assert.Equal(1, CountOf(body, "CombatDamageApplier.WriteDamage("));
            Assert.Contains("c.Damage(hit)", body);
        }

        /// <summary>
        /// 锁③-b：重定向运行时自己**不写字面伤害**（不出现 `CombatDamageApplier.WriteDamage`），
        /// 且 `new HitData()` 只有建筑那一处（对怪走 `DamageEach` 单源）。
        /// </summary>
        [Fact]
        public void SourceLock03b_RuntimeDoesNotWriteASecondDamageFormula()
        {
            string runtime = ReadSource("src", "DamageRedirectRuntime.cs");
            Assert.Equal(0, CountOf(runtime, "CombatDamageApplier.WriteDamage("));
            Assert.Equal(1, CountOf(runtime, "new HitData()"));
            Assert.Equal(1, CountOf(runtime, "SkillCombatHelpers.DamageEach("));
        }

        // ============================================================================================
        // 四、登记点唯一（规格 §0.3-6：漏登一层就静默失效）
        // ============================================================================================

        [Fact]
        public void SourceLock04_Register_IsCalledOnceFromTheExecutor()
        {
            var sites = new List<string>();
            foreach (string file in SourceFiles())
            {
                string text = Norm(file);
                string[] lines = text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].IndexOf("DamageRedirectRuntime.Register(", StringComparison.Ordinal) >= 0)
                    {
                        sites.Add(Path.GetFileName(file) + ":" + (i + 1));
                    }
                }
            }
            Assert.True(sites.Count == 1, "Register 调用点必须恰好 1 处，实际：" + string.Join(" / ", sites));
            Assert.Equal("SkillPayloadExecutor.cs", sites[0].Split(':')[0]);
        }

        /// <summary>
        /// 锁④-b：执行器的 kind 分派里必须有 `case SkillPayloadKind.DamageRedirect:`（switch 无 default ⇒
        /// 漏了这一支就是「能存能读但施放后什么都没发生」的静默失效）。
        /// </summary>
        [Fact]
        public void SourceLock04b_ExecutorSwitchHasTheCase()
        {
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Equal(1, CountOf(executor, "case SkillPayloadKind.DamageRedirect:"));

            // Registration must be preview-gated (规格 §0.3-5：写本体状态必须过试放抑制门)
            string body = SourceLockKit.ExtractMethodBody(executor, "private static int ExecuteDamageRedirect(SkillExecutionContext ctx, PayloadPlan p)");
            Assert.Equal(1, CountOf(body, "ForgePreviewRules.ShouldTouchLocalBody("));
            Assert.Equal(1, CountOf(body, "DamageRedirectRuntime.Register("));
        }

        /// <summary>锁④-c：运行时侧的 Register 同样过试放门（双保险：两条路径任一漏门都会写脏预览态）。</summary>
        [Fact]
        public void SourceLock04c_RuntimeRegisterIsPreviewGated()
        {
            string runtime = ReadSource("src", "DamageRedirectRuntime.cs");
            // 【D7（2026-12-07）锚点随签名更新】：登记时多一个 `string skillId` 形参（档案带技能身份，
            // 开关关断按它对号摘）。锁的**意图**不变：Register 体内试放门恰好 1 处。
            // 锚点仍然写完整签名全文（不缩写为前缀），保留「签名被静默改宽/改窄即红」的原强度。
            // [规格同步 · Stage D] 视觉皮肤需要元素串/魂环年份 ⇒ Register 末尾追加可选参
            // string element = "" / int ringYear = 0；锁的意图（Register 体内试放门恰好 1 处）不变。
            // [规格同步 · 荆棘领域改开关型] 领域载体（persistent_zone）自带领域法阵，不另建重定向法阵
            // ⇒ Register 末尾再追加可选参 bool spawnAura = true；锁的意图（试放门恰好 1 处）不变。
            string body = SourceLockKit.ExtractMethodBody(
                runtime, "public static void Register(Player player, SoulState soul, RedirectParams redirect, float durationSeconds, float now, string skillId, string element = \"\", int ringYear = 0, bool spawnAura = true)");
            Assert.Equal(1, CountOf(body, "ForgePreviewRules.ShouldTouchLocalBody("));
        }

        // ============================================================================================
        // 五、均分口径的源码锚（片 4c-1 必抓变异：去掉 ÷ count ⇒ 必须红）
        // ============================================================================================

        /// <summary>
        /// 锁⑤：`ResolveSplit` 里必须**除以 count**（均分口径）且自带 count = 0 的除零守卫（C16）；
        /// 自身侧必须由 `1 − effRatio` 直算，不许用 `totalDamage - perTarget` 反推。
        /// 规格 §4c-1 把「去掉 ÷ count」（退回旧吃满口径）列为**必抓变异**：这条锁让那个变异在**源码层**就红
        /// （值级红由 <c>DamageRedirectRulesTests.G1_*</c> 负责，两层互不替代）。
        /// </summary>
        [Fact]
        public void SourceLock05_PerTargetFull_DividesByCount_WithZeroGuard()
        {
            string rules = ReadSource("src", "Core", "DamageRedirectRules.cs");
            string body = SourceLockKit.ExtractMethodBody(
                rules, "public static DamageRedirectSplit ResolveSplit(");

            Assert.Contains("totalDamage * effRatio / count", body);
            Assert.Contains("count > 0 ?", body);                 // 除零守卫（C16）
            Assert.Contains("totalDamage * (1f - effRatio)", body); // 自身由 ratio 直算
            Assert.DoesNotContain("float perTarget = totalDamage * effRatio;", body); // 旧吃满口径
            Assert.DoesNotContain("self = totalDamage - perTarget", body);           // 反推自留（40→85）
        }

        /// <summary>
        /// 锁⑤-b：`count` 上钳 8 的判据点唯一（<see cref="DamageRedirectRules.ClampCount"/>），
        /// 且 `EffectiveCount` 只调它、不另写一份上限数字。
        /// </summary>
        [Fact]
        public void SourceLock05b_CountCap_SinglePoint()
        {
            string rules = ReadSource("src", "Core", "DamageRedirectRules.cs");
            string body = SourceLockKit.ExtractMethodBody(rules, "public static int EffectiveCount(int requestedCount, int availableCount)");
            Assert.Contains("ClampCount(requestedCount)", body);
            // 直接写 8 就是第二份上限（数字必须只在 MaxCount 常量上出现一次）
            Assert.DoesNotContain("8", body);
            Assert.Equal(1, CountOf(rules, "public const int MaxCount = 8;"));
        }

        // ============================================================================================
        // 六、cfg 总开关（A2 已拍板：默认开，房主规则锁）
        // ============================================================================================

        [Fact]
        public void SourceLock06_CfgMasterSwitch_DefaultsOn_AndIsReadByRuntime()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            Assert.Equal(1, CountOf(plugin, "public static ConfigEntry<bool> CfgDamageRedirectEnabled;"));
            Assert.Equal(1, CountOf(plugin, "CfgDamageRedirectEnabled = BindRule(\"魂技\", \"伤害重定向\", true,"));
            // 房主规则锁（BindRule）而不是本地键（BindLocal）：A2 把「接不接受拆家」定为服务器规则。
            Assert.Equal(0, CountOf(plugin, "CfgDamageRedirectEnabled = BindLocal("));

            string runtime = ReadSource("src", "DamageRedirectRuntime.cs");
            // 读点必须**恰好一处判定式**（null 安全：cfg 未绑定也不能崩）
            Assert.Equal(1, CountOf(runtime,
                "DouluoPlugin.CfgDamageRedirectEnabled == null || !DouluoPlugin.CfgDamageRedirectEnabled.Value"));
        }

        [Fact]
        public void SourceLock06b_CfgKeyIsMappedForLocalization()
        {
            // 新增 cfg 必须同批登记本地化映射（否则老 cfg 的孤儿清理会把它当陌生键，玩家改了也没提示）
            string rules = ReadSource("src", "Core", "ConfigLocalizationRules.cs");
            Assert.Equal(1, CountOf(rules, "new ConfigLocalizationMapping(\"Skills\", \"DamageRedirect\", \"魂技\", \"伤害重定向\")"));
        }

        // ============================================================================================
        // 七、退世界清理（规格 §3.3-3：ClearAll 挂在统一清场口）
        // ============================================================================================

        [Fact]
        public void SourceLock07_ClearAll_IsWiredToWorldExit()
        {
            string hooks = ReadSource("src", "SkillSpecialHooks.cs");
            string body = SourceLockKit.ExtractMethodBody(hooks, "public static void ResetOnExitWorld()");
            Assert.Equal(1, CountOf(body, "DamageRedirectRuntime.ClearAll();"));
        }

        // ============================================================================================
        // 八、R3 撤销项不许复活 + 词表常量与语法层字面量同值
        // ============================================================================================

        [Fact]
        public void SourceLock08_R3RemovedCapKey_StaysOutOfTheWhitelist()
        {
            // 行为锁（不信文本）：R3 撤掉的单只上限键不在任何 payload 白名单里，写上去必被拒红。
            Assert.DoesNotContain("per_target_cap", SkillParamRules.PayloadParamKeys);
            string error;
            Assert.False(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(SkillPayloadKind.DamageRedirect,
                    SkillParamMap.FromDictionary(new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        { DamageRedirectRules.RedirectModeKey, DamageRedirectRules.ToEnemiesWire },
                        { "per_target_cap", "50" }
                    }, ""), ""), out error));
        }

        /// <summary>
        /// 锁⑧-b：语法层 `RequireSymbol(spec.Params, "redirect_mode", …)` 用的是**字面量**
        /// （`tests/SkillForgeSeedRequiredKeysTests` 的源码锁只认字面量写法）⇒ 这里把字面量与
        /// <see cref="DamageRedirectRules.RedirectModeKey"/> 的等值钉住，任何一侧漂移即红。
        /// 与 `destination_mode` 的 `SkillTeleportTargetsSchemaTests` 同款手法。
        /// </summary>
        [Fact]
        public void SourceLock08b_RequiredKeyLiteral_EqualsTheConstant()
        {
            Assert.Equal("redirect_mode", DamageRedirectRules.RedirectModeKey);
            Assert.Equal("self_take_pct", DamageRedirectRules.SelfTakePctKey);
            Assert.Equal("to_enemies", DamageRedirectRules.ToEnemiesWire);
            Assert.Equal("to_buildings", DamageRedirectRules.ToBuildingsWire);

            string enums = ReadSource("src", "Core", "SkillV2Enums.cs");
            Assert.Contains("RequireSymbol(spec.Params, \"redirect_mode\", ctx, out error)", enums);
            // 五键之外不许偷偷加键：行为锁（不信文本）——per-kind 放行集必须**恰好**是这五枚。
            // 为什么不用文本切块：`case SkillPayloadKind.DamageRedirect:` 在 SkillV2Enums 里有两处
            // （ToWire 的 switch 与 per-kind 白名单），文本锚点会抓错块；而集合相等断言更强、不挑锚点。
            var allowed = new List<string>();
            foreach (string key in SkillParamRules.PayloadParamKeys)
            {
                if (SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.DamageRedirect, key)) allowed.Add(key);
            }
            allowed.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "count", "radius", "ratio", "redirect_mode", "self_take_pct" }, allowed.ToArray());
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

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

        private static string RepoRoot([CallerFilePath] string testFile = "")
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
