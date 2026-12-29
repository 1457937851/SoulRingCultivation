using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 积分-d 收尾批 · 单 1b：B 赋能描述覆盖面 / C 处决窗口漏计价 / 处决描述真源 / executor 级用例
    //
    // 本文件按 commit 分批追加：
    //   ① B（§4）：赋能分支渲染 `empower.attack_payload` + DescribePayload 补 5 支
    //   ② C（§5/R7）：峰值基准含 launch + 窗口费进折入乘区（内置分数逐位不变锁）
    //   ③ §9.2：处决描述读 def.FinisherWindow（非 damage params）+ W18/W04 executor 端到端用例
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class SkillIntegralDBatchTests
    {
        // ---------------------------------------------------------------- 0. 基建

        private static SkillDefV3 Def()
        {
            return new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = 1f };
        }

        private static SkillDefPayloadV3 Block(SkillPayloadKind kind, params string[] kv)
        {
            var p = new SkillDefPayloadV3 { Kind = kind };
            for (int i = 0; i + 1 < kv.Length; i += 2) p.Params[kv[i]] = kv[i + 1];
            return p;
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadSource(string relative)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), relative.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static int CountOccurrences(string text, string token)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(token, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += token.Length;
            }
            return count;
        }

        // ============================================================================================
        // 一、B：赋能描述覆盖面（§4）
        // ============================================================================================

        [Fact]
        public void EmpowerRows_AllRenderTheirAttackPayloadEffect()
        {
            // 库内分布锁（审察实扫口径）：赋能 140 行 / 带 attack_payload 139 / auto 95（全部带载荷）。
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            Assert.Equal(1562, defs.Count);
            int empower = 0, withPayload = 0, autoWithPayload = 0;
            var missing = new List<string>();
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 d = defs[i];
                if (d == null || d.Delivery != SkillDelivery.Empower) continue;
                empower++;
                SkillDefPayloadV3 ap = d.Empower != null ? d.Empower.AttackPayload : null;
                if (ap == null) continue;
                withPayload++;
                if (!d.DescAuto) continue;
                autoWithPayload++;
                // 变异靶：去掉赋能分支的 DescribePayload(emp.AttackPayload) ⇒ 这条会逐行点名
                string desc = SkillForgeDescription.Generate(d);
                string effect = DescribeBlockForTest(ap);
                if (!desc.Contains("附带效果：" + effect)) missing.Add(d.SkillId);
            }
            Assert.Equal(140, empower);
            Assert.Equal(139, withPayload);
            Assert.Equal(95, autoWithPayload);
            Assert.True(missing.Count == 0,
                "以下 desc_auto 赋能行的生成串没有渲染 attack_payload 效果：" + string.Join(", ", missing));
        }

        /// <summary>镜像 DescribePayload 的对外口径（private 方法经公开入口取同串）。</summary>
        private static string DescribeBlockForTest(SkillDefPayloadV3 p)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = 1f };
            def.Payloads.Add(p);
            string full = SkillForgeDescription.Generate(def);
            // Generate 只输出载荷行 + 投送/成本行；取第一行即载荷描述。
            int nl = full.IndexOf('\n');
            return nl < 0 ? full : full.Substring(0, nl);
        }

        [Fact]
        public void DescribePayload_CoversFiveMissingKinds()
        {
            // §4：DescribePayload switch 补 5 支（LaunchProjectile/DamageRedirect/TeleportTargets/AirJump/FootPlatform）。
            Assert.Equal("发射投射物，造成 1.5× 武器伤害（斩击），飞行速度 20，可穿透目标",
                DescribeBlockForTest(Block(SkillPayloadKind.LaunchProjectile,
                    "scale", "1.5", "type", "slash", "speed", "20", "pierce", "1")));

            Assert.Equal("把受到的伤害转移 60%，分给半径 8 米内、至多 4 个敌人",
                DescribeBlockForTest(Block(SkillPayloadKind.DamageRedirect,
                    DamageRedirectRules.RedirectModeKey, DamageRedirectRules.ToEnemiesWire,
                    DamageRedirectRules.RatioKey, "0.6", DamageRedirectRules.RadiusKey, "8",
                    DamageRedirectRules.CountKey, "4")));

            Assert.Equal("把受到的伤害转移 90%，转嫁给半径 8 米内、至多 2 个己方建筑（自身仍承受 0%）",
                DescribeBlockForTest(Block(SkillPayloadKind.DamageRedirect,
                    DamageRedirectRules.RedirectModeKey, DamageRedirectRules.ToBuildingsWire,
                    DamageRedirectRules.RatioKey, "0.9", DamageRedirectRules.RadiusKey, "8",
                    DamageRedirectRules.CountKey, "2", DamageRedirectRules.SelfTakePctKey, "0")));

            Assert.Equal("把范围内至多 3 个目标传送走（半径 6 米）到地图标记点",
                DescribeBlockForTest(Block(SkillPayloadKind.TeleportTargets,
                    "count", "3", "radius", "6", "destination_mode", "to_marked_point")));

            Assert.Equal("空中可再跳 2 段，每段消耗 20 魂力",
                DescribeBlockForTest(Block(SkillPayloadKind.AirJump,
                    AirJumpRules.CountKey, "2", AirJumpRules.SpiritKey, "20")));

            Assert.Equal("脚下生成透明平台（空中漫步）",
                DescribeBlockForTest(Block(SkillPayloadKind.FootPlatform, FootPlatformRules.ModeKey, FootPlatformRules.AirWire)));
            Assert.Equal("脚下生成水面平台（水上行走）",
                DescribeBlockForTest(Block(SkillPayloadKind.FootPlatform, FootPlatformRules.ModeKey, FootPlatformRules.WaterWire)));
        }

        [Fact]
        public void EmpowerDescription_ReadsLaunchCarrierParams()
        {
            // 载体信息（speed/pierce）就在 launch 块 params 里（ReverseLaunch 写入）；赋能行 W01_A01a 是 launch 载荷。
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            SkillDefV3 w01a = null;
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, "W01_A01a", StringComparison.Ordinal)) { w01a = defs[i]; break; }
            }
            Assert.NotNull(w01a);
            Assert.Equal(SkillPayloadKind.LaunchProjectile, w01a.Empower.AttackPayload.Kind);
            string desc = SkillForgeDescription.Generate(w01a);
            // [规格同步 · 2026-12-22 负分调值] W01_A01a 载荷 scale 1.52 → 0.64
            Assert.Contains("附带效果：发射投射物，造成 0.64× 武器伤害（斩击）", desc);
        }

        // ============================================================================================
        // 三、§9.2：处决描述读 def.FinisherWindow（真源），不读 damage params
        // ============================================================================================

        private static string FinisherSentence(SkillFinisherTrigger trigger, float hp, float mult, bool execute = true)
        {
            var def = Def();
            def.Payloads.Add(Block(SkillPayloadKind.Damage, "scale", "1", "type", "slash"));
            def.FinisherWindow = Window(hp, mult, execute);
            def.FinisherWindow.Trigger = trigger;
            return SkillForgeDescription.Generate(def);
        }

        [Fact]
        public void FinisherDescription_LowHp_ReadsWindowAndRendersBothBranches()
        {
            string desc = FinisherSentence(SkillFinisherTrigger.LowHp, 0.1f, 2f);
            Assert.Contains("目标血量低于 10% 时伤害提高 ×2（处决）", desc);
            Assert.Contains("声明 execute 且目标非免疫（Boss/精英/玩家只吃倍率）时直接致死", desc);
            Assert.Contains("致死额 = 当前 HP×50，不再乘倍率", desc);
        }

        [Fact]
        public void FinisherDescription_TriggerWording_StaggeredAndEither()
        {
            string staggered = FinisherSentence(SkillFinisherTrigger.Staggered, 0.1f, 1.5f);
            Assert.Contains("目标处于失衡（削韧硬直）时伤害提高 ×1.5（处决）", staggered);
            Assert.DoesNotContain("血量低于", staggered);

            string either = FinisherSentence(SkillFinisherTrigger.Either, 0.3f, 2f);
            Assert.Contains("目标血量低于 30% 或处于失衡（削韧硬直）时伤害提高 ×2（处决）", either);
        }

        [Fact]
        public void FinisherDescription_DoesNotReadDamageParams()
        {
            // 阻塞①反证：damage 块里写 execute/hp_threshold/scale 而 FinisherWindow 为空 ⇒ **零渲染**（旧规格修法）。
            var def = Def();
            def.Payloads.Add(Block(SkillPayloadKind.Damage, "scale", "2", "type", "slash",
                "execute", "1", "hp_threshold", "0.2"));
            string desc = SkillForgeDescription.Generate(def);
            Assert.DoesNotContain("处决", desc);
            Assert.DoesNotContain("直接致死", desc);
        }

        [Fact]
        public void FinisherDescription_OnlyWhenExecute_AndBuiltinRowsStayManual()
        {
            // 只渲染 Enabled && Execute（未声明 execute 的条件加伤本批不扩，登记为残留）。
            string noExecute = FinisherSentence(SkillFinisherTrigger.LowHp, 0.1f, 2f, execute: false);
            Assert.DoesNotContain("处决", noExecute);

            // 3 条内置处决行 desc_auto 全 false ⇒ 生成器改动对内置展示零影响（回写归单 2）。
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            int checkedRows = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                string id = defs[i].SkillId;
                if (id != "W05_A02a" && id != "W05_A02b" && id != "W06_A07a") continue;
                checkedRows++;
                Assert.False(defs[i].DescAuto);
                Assert.NotNull(defs[i].FinisherWindow);
                Assert.True(defs[i].FinisherWindow.Execute);
                Assert.Contains("（处决）", SkillForgeDescription.Generate(defs[i]));
            }
            Assert.Equal(3, checkedRows);
        }

        [Fact]
        public void SourceLock_FinisherDescriptionReadsWindowNotPayloadParams()
        {
            string src = ReadSource("src/Core/SkillForgeDescription.cs");
            Assert.Equal(1, CountOccurrences(src, "DescribeFinisherWindow(def)"));
            Assert.Contains("def.FinisherWindow", src);
            Assert.Contains("SkillFinisherRules.LethalDamageFactor", src);
            // 生成器里不许出现「从 damage 块读 execute/hp_threshold」的入口
            Assert.DoesNotContain("Get(p, \"execute\")", src);
            Assert.DoesNotContain("Get(p, \"hp_threshold\")", src);
        }

        // ============================================================================================
        // 四、executor 落账口径的端到端用例（镜像表达式 + 源码锁钉住）
        // ============================================================================================

        /// <summary>
        /// 镜像 `SkillPayloadExecutor.ApplySingleBuffEntry` 的次数落账判定（宿主侧不能直接引用：
        /// tests 只引用 Core）。表达式由下面的源码锁钉死，改 executor 而不同步这里 ⇒ 锁红。
        /// </summary>
        private static int ExecutorCharges(int attackCharges, StatusStat stat, int maxStacks)
        {
            bool chargeBased = attackCharges > 0 || SkillChargeRules.IsLegacyChargeStat(stat);
            return chargeBased ? (attackCharges > 0 ? attackCharges : maxStacks) : 0;
        }

        private static SkillDefPayloadV3 FindPayload(IReadOnlyList<SkillDefV3> defs, string skillId)
        {
            for (int i = 0; i < defs.Count; i++)
            {
                if (!string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) continue;
                Assert.Single(defs[i].Payloads);
                return defs[i].Payloads[0];
            }
            Assert.Fail("内置库找不到技能：" + skillId);
            return null;
        }

        private static int ParamInt(SkillDefPayloadV3 p, string key, int fallback)
        {
            string raw;
            if (p.Params == null || !p.Params.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return fallback;
            int v;
            return int.TryParse(raw.Trim(), out v) ? v : fallback;
        }

        [Fact]
        public void ExecutorLevel_W18_DurationParry_SurvivesRepeatedBlocks()
        {
            // 端到端：W18 库内数据（无 attack_charges）→ 按 executor 口径落 Charges=0 →
            // 8 秒窗口内连续三次格挡全部弹反（含落账推导 + 真流水线）。
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            SkillDefPayloadV3 parry = FindPayload(defs, "W18_A02a");
            Assert.Equal("parry", parry.Params["stat"]);
            int attackCharges = ParamInt(parry, SkillParamRules.AttackChargesKey, 0);
            int maxStacks = ParamInt(parry, "max_stacks", 1);
            Assert.Equal(0, attackCharges);                       // 数据锁：W18 无 charges

            int charges = ExecutorCharges(attackCharges, StatusStat.Parry, maxStacks);
            Assert.Equal(0, charges);                             // 非次数型条目（duration 窗口）

            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W18_A02a:parry",
                Stat = StatusStat.Parry,
                Value = 1f,
                MaxStacks = maxStacks,
                Duration = 8f,
                Charges = charges
            }, 10f);
            Assert.False(ledger.HasActiveCharge(StatusStat.Parry, 10f));
            Assert.True(ledger.HasActiveStat(StatusStat.Parry, 10f));

            for (int i = 0; i < 3; i++)
            {
                var res = CombatPipeline.ResolveIncomingPlayerHit(
                    new IncomingDamagePacket { Slash = 300f }, ledger, new PlayerDefenseProfile(),
                    isBlocking: true, now: 10f + i, out bool parried, out _);
                Assert.True(parried, "第 " + (i + 1) + " 次格挡必须弹反（窗口内不限次数）");
                Assert.Equal(0f, res.FinalHealthDamage, 3);
            }
        }

        [Fact]
        public void ExecutorLevel_W04_ChargeParry_DegradesAfterOneBlock()
        {
            // 端到端：W04 库内数据（attack_charges=1）→ Charges=1 → 第 1 次弹反、第 2 次普通格挡。
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            SkillDefPayloadV3 parry = FindPayload(defs, "W04_A07a");
            Assert.Equal("parry", parry.Params["stat"]);
            int attackCharges = ParamInt(parry, SkillParamRules.AttackChargesKey, 0);
            int maxStacks = ParamInt(parry, "max_stacks", 1);
            Assert.Equal(1, attackCharges);

            int charges = ExecutorCharges(attackCharges, StatusStat.Parry, maxStacks);
            Assert.Equal(1, charges);

            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W04_A07a:parry",
                Stat = StatusStat.Parry,
                Value = 1f,
                MaxStacks = maxStacks,
                Duration = 8f,
                Charges = charges
            }, 10f);

            var first = CombatPipeline.ResolveIncomingPlayerHit(
                new IncomingDamagePacket { Slash = 300f }, ledger, new PlayerDefenseProfile(),
                isBlocking: true, now: 10f, out bool parriedFirst, out _);
            Assert.True(parriedFirst);
            Assert.Equal(0f, first.FinalHealthDamage, 3);

            var second = CombatPipeline.ResolveIncomingPlayerHit(
                new IncomingDamagePacket { Slash = 300f }, ledger, new PlayerDefenseProfile(),
                isBlocking: true, now: 11f, out bool parriedSecond, out _);
            Assert.False(parriedSecond, "次数用尽后必须退化为普通格挡");
            Assert.True(second.FinalHealthDamage > 0f);
        }

        [Fact]
        public void SourceLock_ExecutorChargeExpressionIsUnchanged()
        {
            string executor = ReadSource("src/SkillPayloadExecutor.cs");
            Assert.Contains("bool chargeBased = attackCharges > 0 || SkillChargeRules.IsLegacyChargeStat(stat);", executor);
            Assert.Contains("int charges = chargeBased ? (attackCharges > 0 ? attackCharges : maxStacks) : 0;", executor);
        }

        // ============================================================================================
        // 二、C：处决窗口漏计价（§5 / R7）
        // ============================================================================================

        private static SkillDefFinisherWindowV3 Window(float hp, float mult, bool execute)
        {
            return new SkillDefFinisherWindowV3
            {
                Enabled = true,
                Execute = execute,
                Trigger = SkillFinisherTrigger.LowHp,
                HpThreshold = hp,
                Multiplier = mult,
                Cost = 15f
            };
        }

        [Fact]
        public void BuiltinFinisherScores_AreBitIdentical()
        {
            // 库内零「launch+窗口」「empower+窗口」形态 ⇒ C 改动对内置分数必须**逐位不变**（变异靶：C 改错会红）。
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            var expect = new Dictionary<string, float[]>(StringComparer.Ordinal)
            {
                // fix 批 5 · D-16：W05_A02a 带 toggle_origin="1"（44 行之一，魂 0.2%/s ⇒ rate 0.1，duration 缺省 60）
                // ⇒ zone 产分 0.1×60 = 6 → 0.1×1 = 0.1（Δ −5.9）⇒ Total 22.7036 → **16.8036**（Cost 6 不变）。
                // C 平衡批 · C4（2026-12-14）：W05_A02b / W06_A07a 都是缺 angle 的 enemy_front_single
                // ⇒ 目标几何各 +3 分 ⇒ Cost 22.04 → **25.04** / 23.42 → **26.42**，Total 0.6636 → **−2.3364** /
                // 0.7431 → **−2.2569**（W05_A02a 是 self/zone，无目标几何键 ⇒ 逐位不变）。
                // 计价缺口批（2026-12-15）：cost_spirit 每 20 点 +1 分 ⇒ **Cost 列逐位不变**，Total 列按实跑上移：
                //   W05_A02a 16.8036 → **18.0536**（spirit 25 ⇒ +1.25）；
                //   W05_A02b −2.3364 → **−1.0864**（spirit 25 ⇒ +1.25）；
                //   W06_A07a −2.2569 → **−1.1569**（spirit 22 ⇒ +1.1）。
                // 2026-12-22 年份额度改造（额度 = 8 + 6.5×T(年)）：三行 Total 按实跑上升，Cost 列逐位不变——
                //   W05_A02a（槽 2）18.0536 → **18.6468**（quota +0.5932）；
                //   W05_A02b（槽 2）−1.0864 → **−0.4932**（+0.5932）；
                //   W06_A07a（槽 7）−1.1569 → **7.6041**（quota 22.4297 → 31.1908，+8.761）。
                // [规格同步 · 2026-12-22 负分调值] W05_A02b 处决线 hp_threshold 0.15 → 0.10
                // ⇒ 处决线费 −1（0.15/0.05=3 档 → 0.10/0.05=2 档）⇒ Cost 25.04 → **24.04**，Total −0.4932 → **0.5068**。
                // [规格同步 · 2026-12-26 击杀节奏重设] W05_A02a：cd 22/spirit 25 ⇒ 17.2468（Cost 6 不变）；
                // W06_A07a：cd 25/spirit 80 ⇒ 10.4374（Cost 26.42 不变）；W05_A02b 未改。
                { "W05_A02a", new[] { 6f, 17.3468f } },
                { "W05_A02b", new[] { 24.04f, 0.5068f } },
                { "W06_A07a", new[] { 26.42f, 10.4374f } }
            };
            foreach (KeyValuePair<string, float[]> kv in expect)
            {
                SkillDefV3 def = null;
                for (int i = 0; i < defs.Count; i++)
                {
                    if (string.Equals(defs[i].SkillId, kv.Key, StringComparison.Ordinal)) { def = defs[i]; break; }
                }
                Assert.NotNull(def);
                Assert.Equal(kv.Value[0], SkillForgeIntegralRules.Estimate(def).Cost, 3);
                Assert.Equal(kv.Value[1], SkillForgeIntegralRules.Score(def).Value, 4);
            }
        }

        [Fact]
        public void PeakBasis_CountsLaunchBlock_NotJustDamage()
        {
            // 纯 launch + 处决窗口：峰值基准必须取 launch 块 scale（旧版只扫 Damage ⇒ 回落到根倍率 1）。
            var launch = Def();
            launch.Payloads.Add(Block(SkillPayloadKind.LaunchProjectile, "scale", "3", "type", "slash"));
            launch.FinisherWindow = Window(hp: 0.1f, mult: 2f, execute: true);
            float launchCost = SkillForgeIntegralRules.Estimate(launch).Cost;

            var damage = Def();
            damage.Payloads.Add(Block(SkillPayloadKind.Damage, "scale", "3", "type", "slash"));
            damage.FinisherWindow = Window(hp: 0.1f, mult: 2f, execute: true);
            float damageCost = SkillForgeIntegralRules.Estimate(damage).Cost;

            // 两种块同尺：块内 TieredCost(3)=8；窗口 = TieredCost(3×2)−TieredCost(3) = 20−8 = 12，
            // 再加阈值费 2（hp 0.1 / 步 0.05）⇒ 合计 8 + 14 = 22。
            Assert.Equal(22f, damageCost, 3);
            Assert.Equal(22f, launchCost, 3);
            Assert.Equal(damageCost, launchCost, 4);

            // 反证：把 launch 换成不参与峰值基准的块（dot），窗口只能取根倍率 1
            // ⇒ 窗口费 = TieredCost(2)−TieredCost(1) + 2 = 4 + 2 = 6（launch 支的窗口费是 14）。
            var dot = Def();
            dot.Payloads.Add(Block(SkillPayloadKind.Dot, "scale", "3", "type", "slash", "duration", "2"));
            dot.FinisherWindow = Window(hp: 0.1f, mult: 2f, execute: true);
            float dotCost = SkillForgeIntegralRules.Estimate(dot).Cost;
            float dotBlock = SkillForgeIntegralRules.PayloadCost(dot, dot.Payloads[0]);
            Assert.Equal(dotBlock + 6f, dotCost, 3);
        }

        [Fact]
        public void PeakBasis_IncludesEmpowerAttackPayloadLaunch()
        {
            // R7：自定义 empower+launch+execute ⇒ 峰值基准要含 empower.attack_payload 的 launch scale。
            var emp = Def();
            emp.Delivery = SkillDelivery.Empower;
            emp.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 1,
                AttackPayload = Block(SkillPayloadKind.LaunchProjectile, "scale", "3", "type", "slash")
            };
            emp.FinisherWindow = Window(hp: 0.1f, mult: 2f, execute: true);
            // 单发 launch(3) = 8 + 窗口（峰值基准 3 ⇒ 12+2）14 ⇒ 每次触发 22，触发 1 次
            Assert.Equal(22f, SkillForgeIntegralRules.Estimate(emp).Cost, 3);
        }

        [Fact]
        public void WindowCost_FoldsIntoEveryEmpowerTrigger()
        {
            // 窗口费必须随单发进折入乘区：3 次触发的窗口费 = 3 × 1 次触发的窗口费（旧版只加一次 ⇒ 相等 = 红）。
            float per = WindowDeltaForEmpower(1);
            float three = WindowDeltaForEmpower(3);
            Assert.True(per > 0f);
            Assert.Equal(per * 3f, three, 3);
        }

        private static float WindowDeltaForEmpower(int triggers)
        {
            var withWindow = Def();
            withWindow.Delivery = SkillDelivery.Empower;
            withWindow.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = triggers,
                AttackPayload = Block(SkillPayloadKind.Damage, "scale", "2", "type", "slash")
            };
            withWindow.FinisherWindow = Window(hp: 0.1f, mult: 2f, execute: true);

            var without = Def();
            without.Delivery = SkillDelivery.Empower;
            without.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = triggers,
                AttackPayload = Block(SkillPayloadKind.Damage, "scale", "2", "type", "slash")
            };
            without.FinisherWindow = Window(hp: 0.1f, mult: 2f, execute: false);
            return SkillForgeIntegralRules.Estimate(withWindow).Cost - SkillForgeIntegralRules.Estimate(without).Cost;
        }

        [Fact]
        public void SourceLock_WindowCostIsNotAddedTwice()
        {
            // 2026-12-22 伤害当量池：处决窗口拆成「当量增量 windowEq + 固定项 windowFixed」两半，
            // 只在一处乘 windowMult 后并入当量池/固定项（不另调旧 FinisherWindowCost 加法口，防算重）。
            string src = ReadSource("src/Core/SkillForgeIntegralRules.cs");
            Assert.Equal(1, CountOccurrences(src, "FinisherWindowParts(def, out windowEq, out windowFixed);"));
            Assert.Equal(1, CountOccurrences(src, "equivalent += windowEq * windowMult;"));
            Assert.Equal(1, CountOccurrences(src, "fixedCost += windowFixed * windowMult;"));
            Assert.Contains("MaxOfBlockScale(def, def.Empower.AttackPayload, best)", src);
            Assert.DoesNotContain("cost += FinisherWindowCost(def);", src);
        }

        [Fact]
        public void SourceLock_EmpowerBranchRendersAttackPayload()
        {
            string src = ReadSource("src/Core/SkillForgeDescription.cs");
            Assert.Equal(1, CountOccurrences(src, "DescribePayload(def, emp.AttackPayload)"));
            Assert.Equal(1, CountOccurrences(src, "case SkillPayloadKind.LaunchProjectile:"));
            Assert.Equal(1, CountOccurrences(src, "case SkillPayloadKind.DamageRedirect:"));
            Assert.Equal(1, CountOccurrences(src, "case SkillPayloadKind.TeleportTargets:"));
            Assert.Equal(1, CountOccurrences(src, "case SkillPayloadKind.AirJump:"));
            Assert.Equal(1, CountOccurrences(src, "case SkillPayloadKind.FootPlatform:"));
        }
    }
}
