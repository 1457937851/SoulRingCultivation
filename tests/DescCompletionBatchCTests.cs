using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 描述补全收尾批 · 批 C（§7 trigger / §8 杂项 / §9 小单）
    // 口径：按运行期形态（SkillBaselineFile.Load(v4)）跑 Generate；计数动态复算。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class DescCompletionBatchCTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static IReadOnlyList<SkillDefV3> LoadV4()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult r = SkillBaselineFile.Load(path);
            Assert.True(r.Ok, "v4 内置库载入失败：" + r.Status + " " + r.Error);
            return r.Defs;
        }

        private static List<SkillDefV3> AutoRows()
        {
            var rows = new List<SkillDefV3>();
            IReadOnlyList<SkillDefV3> defs = LoadV4();
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i].DescAuto) rows.Add(defs[i]);
            }
            return rows;
        }

        private static SkillDefV3 Find(string id)
        {
            IReadOnlyList<SkillDefV3> defs = LoadV4();
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i].SkillId == id) return defs[i];
            }
            Assert.Fail("库里找不到技能：" + id);
            return null;
        }

        // ---------------------------------------------------------------- §7 #17 empower HitRadius（3 行）

        [Fact]
        public void Trigger_EmpowerHitRadius_SaysSplashAroundTarget()
        {
            var rows = new List<string>();
            foreach (SkillDefV3 d in AutoRows())
            {
                if (d.Empower != null && d.Empower.HitRadius > 0f) rows.Add(d.SkillId);
            }
            Assert.Equal(3, rows.Count);                   // W07_A03a / W07_A03b / W08_A04a
            foreach (string id in rows)
            {
                Assert.Contains("波及目标周围 3 米内的敌人", SkillForgeDescription.Generate(Find(id)));
            }
        }

        // ---------------------------------------------------------------- §7 #20 terrain_mult（2 行，只认岩矿）

        [Fact]
        public void Trigger_TerrainMult_SaysRockAndOreOnly()
        {
            var rows = new List<string>();
            foreach (SkillDefV3 d in AutoRows())
            {
                string desc = SkillForgeDescription.Generate(d);
                if (desc.Contains("对岩石/矿石伤害 ×")) rows.Add(d.SkillId);
                Assert.DoesNotContain("对地形伤害", desc);   // 树/原木不乘 ⇒ 不能说「地形」
            }
            Assert.Equal(2, rows.Count);                   // W15_A01a / W15_A01b
            Assert.Contains("对岩石/矿石伤害 ×2", SkillForgeDescription.Generate(Find("W15_A01a")));
        }

        // ---------------------------------------------------------------- §7 #30 reactive charges + hit_timing（2 行）

        [Fact]
        public void Trigger_ReactiveWindow_SaysTimingAndCharges()
        {
            var rows = new List<string>();
            foreach (SkillDefV3 d in AutoRows())
            {
                string desc = SkillForgeDescription.Generate(d);
                if (desc.Contains("窗口内可反击")) rows.Add(d.SkillId);
            }
            Assert.Equal(2, rows.Count);                   // 适配器恒回填 charges ⇒ 两行都渲
            string a = SkillForgeDescription.Generate(Find("W18_A01a"));
            string b = SkillForgeDescription.Generate(Find("W18_A01b"));
            Assert.Contains("格挡成功时触发", a);
            Assert.Contains("窗口内可反击 1 次", a);
            Assert.Contains("窗口内可反击 3 次", b);
        }

        // ---------------------------------------------------------------- §7 #21 control_dr（2 行，实值推导）

        [Fact]
        public void Trigger_ControlDr_DescribesLadderFromValues()
        {
            var rows = new List<string>();
            foreach (SkillDefV3 d in AutoRows())
            {
                string desc = SkillForgeDescription.Generate(d);
                if (desc.Contains("同类控制递减")) rows.Add(d.SkillId);
            }
            Assert.Equal(2, rows.Count);                   // W15_A01a / W15_A01b
            string desc1 = SkillForgeDescription.Generate(Find("W15_A01a"));
            Assert.Contains("3 秒内前 4 次全额", desc1);
            Assert.Contains("第 5 次减半（×0.5）", desc1);
            Assert.Contains("第 6 次起完全免控", desc1);

            // 纯函数：换一套值必须跟着变（禁钉字面）
            var cfg = new SkillControlDrConfig(true, 0.25f, 5f, 4);
            string custom = SkillControlDrRules.DescribeLadder(cfg);
            Assert.Contains("5 秒内前 2 次全额", custom);
            Assert.Contains("第 3 次减半（×0.75）", custom);
            Assert.Contains("第 4 次起完全免控", custom);
            Assert.False(custom.Contains("前 4 次"), "阶梯文案钉死了内置字面：" + custom);

            // 永不免疫 ⇒ 半额平台（不出现「免控」）
            string never = SkillControlDrRules.DescribeLadder(new SkillControlDrConfig(true, 0.5f, 3f, 0));
            Assert.Contains("（不免疫）", never);
            Assert.DoesNotContain("完全免控", never);
            Assert.Equal("", SkillControlDrRules.DescribeLadder(null));
        }

        // ---------------------------------------------------------------- §8 杂项（各 1 行）

        [Fact]
        public void Misc_CleanseHealBreakAllyShare()
        {
            Assert.Contains("清除全部负面状态", SkillForgeDescription.Generate(Find("W06_A09a")));
            // P3 §4.1（裁决③方案甲）：目标层已说同一友军半径圈 ⇒ heal 句只留「给友军」，半径不在 payload 句重复。
            // legacy 退役批·R1b（§4.2 heal/cleanse radius 族）：W10_A07a 的 payload radius 键已搬到
            // target_params.radius（单宿归）⇒ 原「同值才抑」的**触发键**消失，heal 句一度退化成「回复 N 生命」（残债）。
            // legacy 退役批·R3c（残债清账）：生成器补 targeting 层回落——目标层确为友军半径圈时就仍说「给友军」，
            // 半径事实由目标层那一句独担（不重复）。覆盖库内两条 auto 行：W10_A07a（8 米）/ W17_A06a（10 米）。
            string heal = SkillForgeDescription.Generate(Find("W10_A07a"));
            // [规格同步 · 2026-12-25 组合拳批] W10_A07a heal amount 45→90
            Assert.Contains("回复 90 生命给友军", heal);
            Assert.Contains("半径 8 米内的友军", heal);          // 半径事实仍在（目标层 = 几何单源）
            Assert.DoesNotContain("（8 米内的友军）", heal);     // payload 句不再括注半径
            string brk = SkillForgeDescription.Generate(Find("W15_A06a"));
            // [规格同步 · 2026-12-25 组合拳批 · 订正] W15_A06a 只改 target_params.radius 8→28（「落点半径」句）；
            // 「破坏 N 米内」读的是载荷自己的破坏半径（仍 8），不动。
            Assert.Contains("破坏 8 米内的岩石、矿石", brk);
            Assert.DoesNotContain("破坏范围内地形与树木", brk);
            string share = SkillForgeDescription.Generate(Find("W17_A08a"));
            Assert.Contains("把所受伤害的 30%", share);        // 定量结构保住
            // [规格同步 · 2026-12-25 组合拳批] W17_A08a target_params.radius 12→30 后与载荷自身半径(12)不再同值
            // ⇒ 生成器在载荷句里显式写「分摊给 12 米内的友军」（口径仍一致：目标层那句给 30 米）。
            Assert.Contains("分摊给 12 米内的友军", share);
            Assert.Contains("持续 15 秒", share);
            // [规格同步 · 2026-12-25 组合拳批] W17_A08a target_params.radius 12→30
            Assert.Contains("半径 30 米内的友军", share);       // 半径事实仍在目标层

            // 三项都只 1 行（动态复算，防「顺手多渲」）
            int cleanse = 0, healRadius = 0, healPayloadRadiusRows = 0, breakTerrain = 0, shareRows = 0;
            foreach (SkillDefV3 d in AutoRows())
            {
                string desc = SkillForgeDescription.Generate(d);
                if (desc.Contains("清除全部负面状态")) cleanse++;
                if (desc.Contains("生命给友军")) healRadius++;
                if (desc.Contains("破坏 ")) breakTerrain++;
                if (desc.Contains("分摊给")) shareRows++;
                if (HasHealRadiusPayload(d)) healPayloadRadiusRows++;
            }
            Assert.Equal(1, cleanse);
            Assert.Equal(2, healRadius);          // R3c：W10_A07a / W17_A06a 两条友军圈 heal 行说「给友军」
            Assert.Equal(1, breakTerrain);
            Assert.Equal(1, shareRows);
            // 结构复算（P3 §4.1 + R3c 口径）：auto 行里「heal 载荷自带半径 **或** 目标层是友军半径圈」的条数
            // == 「说给友军」的条数（条件抑制既不漏也不滥；措辞↔结构双算，禁钉字面表）。
            // R1b 后 payload radius 全搬 target_params ⇒ 结构侧判据补 targeting 层；R3c 恢复措辞后两侧同为 2。
            Assert.Equal(healPayloadRadiusRows, healRadius);
        }

        // ---------------------------------------------------------------- §9 小单

        /// <summary>
        /// 「heal 句该不该说给友军」的结构侧判据（P3 §4.1 + R3c 口径）：
        /// ① heal 载荷自带半径（&gt;0）；**或** ② payload radius 已按单宿归搬进 target_params 后，
        /// 目标层确为友军半径圈（`allies_radius`，或 `enemy_circle_self` + `creature_filter=friendly`，
        /// 且 delivery ∉ {empower, persistent_zone} —— 那两种投送位的目标层本就静默）。
        /// 判据与生成器 <c>TryGetAllyCircleRadius</c> 同源同形（测试侧独立复算，不引用私有方法）。
        /// </summary>
        private static bool HasHealRadiusPayload(SkillDefV3 d)
        {
            if (d == null || d.Payloads == null) return false;
            bool hasHeal = false;
            for (int i = 0; i < d.Payloads.Count; i++)
            {
                SkillDefPayloadV3 payload = d.Payloads[i];
                if (payload == null || payload.Kind != SkillPayloadKind.HealResource) continue;
                hasHeal = true;
                string raw;
                if (payload.Params == null || !payload.Params.TryGetValue("radius", out raw)) continue;
                float radius;
                if (float.TryParse(raw, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out radius) && radius > 0f)
                {
                    return true;
                }
            }
            if (!hasHeal) return false;
            if (d.Delivery == SkillDelivery.Empower || d.Delivery == SkillDelivery.PersistentZone) return false;
            bool allyCircle = d.Targeting == SkillTargeting.AlliesRadius
                || (d.Targeting == SkillTargeting.EnemyCircleSelf
                    && string.Equals(TargetText(d, "creature_filter"), "friendly", StringComparison.Ordinal));
            if (!allyCircle) return false;
            string tpRaw;
            if (d.TargetParams == null || !d.TargetParams.TryGetValue("radius", out tpRaw)) return false;
            float tpRadius;
            return float.TryParse(tpRaw, System.Globalization.NumberStyles.Float,
                       System.Globalization.CultureInfo.InvariantCulture, out tpRadius) && tpRadius > 0f;
        }

        private static string TargetText(SkillDefV3 d, string key)
        {
            string raw;
            return d.TargetParams != null && d.TargetParams.TryGetValue(key, out raw) ? raw : "";
        }

        private static string Src(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts)));
        }

        [Fact]
        public void D1_StaleFourStatComments_AreGone_AndUnrelatedOnesUntouched()
        {
            // 8 处同语义陈旧注释全部改成「旧三」（闭集成员：counter_attack / next_attack_pct / death_ward；
            // `parry` 已于 2026-12-10 积分-d 移出，注释却写「旧四」）。
            Assert.Contains("旧三 stat", Src("src", "SkillPayloadExecutor.cs"));
            Assert.Contains("旧三 stat", Src("src", "Core", "SkillChargeRules.cs"));
            Assert.DoesNotContain("旧四", Src("src", "SkillPayloadExecutor.cs"));
            Assert.DoesNotContain("旧四", Src("src", "Core", "SkillChargeRules.cs"));
            Assert.Contains("旧三 stat", Src("tests", "AttackChargesPlanTests.cs"));
            Assert.Contains("旧三 stat", Src("tests", "BlockStunTests.cs"));
            Assert.Contains("旧三 stat", Src("tests", "SkillChargeRulesTests.cs"));
            Assert.Contains("旧三闭集", Src("tests", "HitImmuneRulesTests.cs"));

            // 无关的「旧四」（世界钩子旗标 / 探针字段 / 位移模式 / 魂环图层）禁碰：必须原样留着
            Assert.Contains("旧四", Src("src", "WorldHookRuntime.cs"));
            Assert.Contains("旧四", Src("tests", "ProbeWaveBTests.cs"));
            Assert.Contains("旧四", Src("tests", "SkillDisplacementFamilyTests.cs"));
            Assert.Contains("旧四", Src("tests", "SoulRingVisualStyleRulesTests.cs"));
        }

        [Fact]
        public void Finisher_EnabledWithoutExecute_SaysConditionalDamageNotLethal()
        {
            // §9 小单 3：Enabled && !Execute 可达（TryWriteExecuteToggle(false) 只拨 Execute），
            // 运行期倍率只吃 Enabled ⇒ 必须说「条件加伤（不致死）」，且不许出现致死句。
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            def.Delivery = SkillDelivery.Instant;
            def.FinisherWindow = new SkillDefFinisherWindowV3
            {
                Enabled = true,
                Trigger = SkillFinisherTrigger.LowHp,
                HpThreshold = 0.3f,
                Multiplier = 2f,
                Execute = false,
            };
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("目标血量低于 30% 时伤害提高 ×2", desc);
            Assert.Contains("（不致死）", desc);
            Assert.DoesNotContain("直接致死", desc);

            // 带 execute 的老形态一字不变（内置 3 行手写、desc_auto=false 零影响）
            def.FinisherWindow.Execute = true;
            string exec = SkillForgeDescription.Generate(def);
            Assert.Contains("（处决）", exec);
            Assert.Contains("直接致死", exec);
            Assert.DoesNotContain("（不致死）", exec);
        }

        [Fact]
        public void Misc_MarkBlastFlat_StaysSilent_DeadKey()
        {
            // 审察 B1：#23 mark_blast_flat=60 是死键（scale 在场时 DetonateMark 走 if 分支），
            // 现描述「0.5× 引爆」与运行期逐位一致 ⇒ **禁渲染** 60 固伤（否则造新假话）。
            // legacy 退役批·R1b（§4.5）：`mark=w06_poison` 也已在库内退役 ⇒ 整段标记/引爆文案归零（「0.5×」只活在那句话里）。
            // 另三项锁保持不变：标记键名 / 固伤 60 / 「额外固定伤害」都不得重新出现在本行。
            string desc = SkillForgeDescription.Generate(Find("W06_A03a"));
            // 2026-12-22 自动描述四条登记不修项（debuff-dot 倍率）：`0.5×` 现在来自运行期真消费的 `scale=0.5`
            // （每跳系数，见 ExecuteApplyDebuff 的 Dot 支）而不是死键 mark_blast_flat=60；死键锁的其余负项逐条不变。
            Assert.Contains("每 1 秒造成 0.5× 武器伤害", desc);
            Assert.DoesNotContain("w06_poison", desc);
            Assert.DoesNotContain("标记", desc);
            Assert.DoesNotContain("引爆", desc);
            Assert.DoesNotContain("额外固定伤害", desc);
            Assert.DoesNotContain("60", desc);
            // max_stacks=5 在 debuff-dot 路径零消费点（不叠层）⇒ 不印「层」假话
            Assert.DoesNotContain("层", desc);
        }
    }
}
