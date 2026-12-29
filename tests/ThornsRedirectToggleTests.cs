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
    /// 荆棘领域（`W12_A09a`）**改开关型**（尘 2026-12-21 拍板：与工坊领域同走 toggle 基础设施，复用一切现成语义）。
    ///
    /// <para><b>本片真正新增的风险面只有一条</b>：领域载体（persistent_zone）**自带领域法阵**，而伤害重定向
    /// 皮肤（<c>DdDamageRedirectAura</c>）会在登记档案时再建一圈法阵 —— 两条 damage_redirect 数据（荆棘领域 /
    /// 工坊领域）改开关型后都会撞上「叠两圈法阵」。判据单源
    /// <see cref="DamageRedirectRules.ShouldSpawnAura"/>：只影响**皮肤**，不影响伤害分流与开关关断清账。</para>
    /// <list type="number">
    /// <item><b>判据是 Core 纯函数</b>：<c>persistent_zone</c> 不建 / 其余形态照旧建（值级真值表）。</item>
    /// <item><b>数据形状</b>：v4 随包库里 W12_A09a 必须是 persistent_zone + toggle_origin="1" + duration=0
    ///   + 无 drain 键（荆棘领域不持续耗魂），且惩罚/价款原样（cd 26 / cost_spirit 34 / 五键载荷）。</item>
    /// <item><b>语义闭环</b>：编译出的 plan 必须落在 <see cref="SkillToggleRules.IsTogglePlan"/> 判据面上
    ///   （开=不写 CD / 关=写完整 CD / HUD 槽显示「关」都挂在这个判据上），且关断按身份摘档案。</item>
    /// <item><b>宿主接线</b>：执行器用 plan 的投送形态算判据、Register 用 <c>spawnAura</c> 门住 EnsureFor
    ///   （tests 不引用插件工程 ⇒ 源码锁，与仓里既有 Redirect 锁同口径）。</item>
    /// </list>
    /// </summary>
    public sealed class ThornsRedirectToggleTests
    {
        private const string ThornsId = "W12_A09a";

        // ============================================================================================
        // 一、aura 判据真值表（Core 纯函数）
        // ============================================================================================

        [Fact]
        public void ShouldSpawnAura_PersistentZone_DoesNotSpawnTheRedirectAura()
        {
            // 领域载体自带法阵 ⇒ 不另建（否则叠两圈：领域一圈 + 重定向一圈，两个半径各画各的）
            Assert.False(DamageRedirectRules.ShouldSpawnAura(SkillDelivery.PersistentZone));
        }

        [Theory]
        [InlineData(SkillDelivery.Instant)]
        [InlineData(SkillDelivery.Projectile)]
        [InlineData(SkillDelivery.ChainJump)]
        [InlineData(SkillDelivery.DashMove)]
        [InlineData(SkillDelivery.ChannelHold)]
        [InlineData(SkillDelivery.ReactiveWindow)]
        [InlineData(SkillDelivery.Empower)]
        [InlineData(SkillDelivery.None)]
        public void ShouldSpawnAura_NonZoneDeliveries_StillSpawn(SkillDelivery kind)
        {
            // 没有领域法阵可借 ⇒ 由重定向皮肤自己画（改前的荆棘领域就是 instant + 这圈法阵）
            Assert.True(DamageRedirectRules.ShouldSpawnAura(kind));
        }

        [Fact]
        public void ShouldSpawnAura_CoversEveryDeclaredDeliveryKind()
        {
            // 词表闭集全扫：除 persistent_zone 外全部为 true（新形态词若将来落地，本用例会提醒过一遍）
            var spawned = new List<string>();
            var skipped = new List<string>();
            foreach (SkillDelivery kind in Enum.GetValues(typeof(SkillDelivery)))
            {
                if (DamageRedirectRules.ShouldSpawnAura(kind)) spawned.Add(kind.ToString());
                else skipped.Add(kind.ToString());
            }
            Assert.Equal(new[] { "PersistentZone" }, skipped.ToArray());
            Assert.Equal(Enum.GetValues(typeof(SkillDelivery)).Length - 1, spawned.Count);
        }

        // ============================================================================================
        // 二、数据形状（真源 = 随包内置库 v4，走运行时同一条载入链）
        // ============================================================================================

        [Fact]
        public void Data_ThornsDomain_IsAZoneToggle_WithoutHiddenDurationOrDrain()
        {
            SkillDefV3 def = FindShipped(ThornsId);
            Assert.Equal(SkillDelivery.PersistentZone, def.Delivery);
            Assert.Null(def.Toggle);   // v4 无 toggle 层：开关语义由 zone 层三键承载

            string origin;
            Assert.True(def.DeliveryParams.TryGetValue(SkillParamRules.ToggleOriginParamKey, out origin) && origin == "1",
                "W12_A09a 缺 toggle_origin=\"1\"（开关型身份 / 域活性账本判别的唯一依据）");
            string duration;
            Assert.True(def.DeliveryParams.TryGetValue("duration", out duration), "zone 层缺 duration 键（缺键 = 1s 缺省）");
            Assert.Equal("0", duration);   // ⇒ DeliveryPlan.Duration = 0 ⇒ 档案永久（无隐藏时限）
            // 荆棘领域不持续耗魂：v3 源 toggle.drain_per_sec=0 ⇒ 迁移器折算不出任何 drain_*_pct 键
            Assert.False(def.DeliveryParams.ContainsKey("drain_spirit_pct"));
            Assert.False(def.DeliveryParams.ContainsKey("drain_hp_pct"));
            Assert.False(def.DeliveryParams.ContainsKey("drain_stamina_pct"));

            // [规格同步 · 2026-12-26 击杀节奏重设] Step1 回填：cd 1→10 / cost_spirit 1→15；载荷五键结构不变
            Assert.Equal(10f, def.Cd);
            Assert.Equal(15f, def.CostSpirit);
            Assert.Equal(0f, def.CostHp);
            Assert.Equal(0f, def.CostStamina);
            SkillDefPayloadV3 redirect = Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.DamageRedirect, redirect.Kind);
            Assert.Equal(5, redirect.Params.Count);
            Assert.Equal("to_enemies", redirect.Params["redirect_mode"]);
            Assert.Equal("0.6", redirect.Params["ratio"]);
            Assert.Equal("8", redirect.Params["radius"]);
            Assert.Equal("4", redirect.Params["count"]);
            Assert.Equal("0", redirect.Params["self_take_pct"]);
            // 开关载体上 damage_redirect 的时机必须显式 on_cast（防领域每跳重登记档案）
            Assert.Equal("on_cast", redirect.Timing);
        }

        [Fact]
        public void Data_ThornsDomain_DescSaysToggleNotPersistentUntilRecast()
        {
            SkillDefV3 def = FindShipped(ThornsId);
            // 文案随开关形态走：说「再按一次关闭」，不再留下「持续到再次施放」的瞬发说法；
            // 数值（60% / 8 米 / 4 个 / 40%）一个字符不改。
            Assert.Contains("再按一次关闭", def.DisplayDesc);
            Assert.DoesNotContain("持续到再次施放", def.DisplayDesc);
            Assert.Contains("60%", def.DisplayDesc);
            Assert.Contains("8 米", def.DisplayDesc);
            Assert.Contains("4 个敌人", def.DisplayDesc);
            Assert.Contains("40%", def.DisplayDesc);
        }

        [Fact]
        public void Data_ThornsDomain_LintsSaveable_WithNoRed()
        {
            SkillDefV3 def = FindShipped(ThornsId);
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, SkillDefV3Lint.PackagingGateOptions());
            var reds = new List<string>();
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (report.Issues[i].Severity == SkillDefLintSeverity.Red) reds.Add(report.Issues[i].Code);
            }
            Assert.True(report.CanSave, "W12_A09a 必须零红码（红 = 存不了/端内按不出来）：" + string.Join(",", reds));
            Assert.Empty(reds);
        }

        // ============================================================================================
        // 三、语义闭环（编译出的 plan → 开关判据 / 关断清账）
        // ============================================================================================

        [Fact]
        public void Plan_ThornsDomain_IsATogglePlan_AndClosesWithFullCooldown()
        {
            SkillDefV3 def = FindShipped(ThornsId);
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), "W12_A09a 编译失败：" + error);

            Assert.Equal(SkillDelivery.PersistentZone, plan.Delivery.Kind);
            Assert.True(plan.Delivery.ToggleOrigin);
            Assert.Equal(0f, plan.Delivery.Duration);
            // 开关判据：这一条为真才有「开不写 CD / 关写完整 CD / HUD 槽显示『关』」三条现成语义
            Assert.True(SkillToggleRules.IsTogglePlan(plan));
            // 关断（手动关）⇒ 写完整 CD（26s，取 plan.Cd）
            Assert.True(SkillToggleRules.ShouldStartCooldownOnExit(SkillToggleExitReason.Manual));
            Assert.Equal(10f, plan.Cd);   // [规格同步 · 2026-12-26 击杀节奏重设] cd 1→10
            // 皮肤归属：领域载体不另建重定向法阵
            Assert.False(DamageRedirectRules.ShouldSpawnAura(plan.Delivery.Kind));
            // 打开后允许再按关闭（守卫 0.4s；开关技不是「再施放无效」的一次性技）
            Assert.True(SkillToggleRules.ShouldAllowOff(0.5f));
            Assert.False(SkillToggleRules.ShouldAllowOff(0.2f));
        }

        [Fact]
        public void ToggleOff_ClearsItsOwnProfile_NowThatThornsIsAlsoAToggle()
        {
            // 改前的口径里荆棘领域是「瞬发永久、无人认领」，所以工坊领域关断必须**避开**它（D7 锁②）。
            // 改后两条都是开关技 ⇒ 关谁就摘谁自己那份（互相不误伤）仍然成立，且各自都能关掉自己。
            Assert.True(DamageRedirectRules.ShouldClearOnToggleOff("W12_A09a", "W12_A09a"));
            Assert.True(DamageRedirectRules.ShouldClearOnToggleOff("W16_A08a", "W16_A08a"));
            Assert.False(DamageRedirectRules.ShouldClearOnToggleOff("W12_A09a", "W16_A08a"));
            Assert.False(DamageRedirectRules.ShouldClearOnToggleOff("W16_A08a", "W12_A09a"));
        }

        // ============================================================================================
        // 四、宿主接线源码锁（执行器算判据 + Register 门住皮肤）
        // ============================================================================================

        [Fact]
        public void SourceLock_ExecutorComputesSpawnAuraFromPlanDeliveryKind()
        {
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            string body = SourceLockKit.ExtractMethodBody(executor,
                "private static int ExecuteDamageRedirect(SkillExecutionContext ctx, PayloadPlan p)");

            Assert.Equal(1, CountOf(body, "DamageRedirectRules.ShouldSpawnAura("));
            Assert.Contains("ctx.Plan.Delivery.Kind", body);
            Assert.Contains(": SkillDelivery.Instant", body);

            // 判据结果必须真的传进 Register（否则算了不用 = 白算，会照旧叠两圈）
            int at = executor.IndexOf("DamageRedirectRuntime.Register(", StringComparison.Ordinal);
            Assert.True(at > 0, "执行器里找不到登记点");
            int semi = executor.IndexOf(';', at);
            Assert.True(semi > at, "登记语句没有以分号收尾");
            string call = executor.Substring(at, semi - at);
            Assert.Contains("redirectSpawnAura", call);
            Assert.Contains("ctx.Plan.SkillId", call);
            Assert.Contains("duration", call);
        }

        [Fact]
        public void SourceLock_Register_StillRegistersAndClearsTheProfile_OnlyTheAuraIsGated()
        {
            string runtime = ReadSource("src", "DamageRedirectRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(runtime,
                "public static void Register(Player player, SoulState soul, RedirectParams redirect, float durationSeconds, float now, string skillId, string element = \"\", int ringYear = 0, bool spawnAura = true)");

            // 档案登记（s_profiles.Remove + Add）不受 spawnAura 影响：关掉的是皮肤，不是转伤
            Assert.Equal(1, CountOf(body, "s_profiles.Add(soul, profile);"));
            // 只有 EnsureFor 那一处被 spawnAura 门住，且门在同一个 if 上（顺带保 player == m_localPlayer）
            Assert.Equal(1, CountOf(body, "DdDamageRedirectAura.EnsureFor("));
            Assert.Contains("if (player == Player.m_localPlayer && spawnAura)", body);
            Assert.DoesNotContain("spawnAura", body.Replace("if (player == Player.m_localPlayer && spawnAura)", ""));

            // 关断清账照旧按身份摘（与皮肤无关）
            string clear = SourceLockKit.ExtractMethodBody(runtime, "public static bool ClearFor(SoulState soul, string skillId)");
            Assert.Contains("DamageRedirectRules.ShouldClearOnToggleOff(profile.SkillId, skillId)", clear);
        }

        [Fact]
        public void SourceLock_ToggleOffPath_ClearsRedirectThroughTheSingleOwnedStateHook()
        {
            string system = ReadSource("src", "SkillSystem.cs");
            string helper = SourceLockKit.ExtractMethodBodyCode(system, "private static void RemoveToggleOwnedState");
            Assert.Contains("DamageRedirectRuntime.ClearFor(soul, skillId)", helper);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefV3 FindShipped(string skillId)
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "随包内置技能库必须可整份载入，实际 status=" + result.Status + " error=" + result.Error);
            for (int i = 0; i < result.Defs.Count; i++)
            {
                if (result.Defs[i] != null && string.Equals(result.Defs[i].SkillId, skillId, StringComparison.Ordinal)) return result.Defs[i];
            }
            Assert.Fail("随包内置库里找不到 " + skillId);
            return null;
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

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
