using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 片 3b staged 迁移全锁面（规格 spec-forge-ui-w3b-schema-2026-12-09.md §4 M1~M9）
    // 全部用例都在**内存里**跑归档的 v3 库（片 4a-2 搬库后 = `dev/migration/skill_baseline_v3.json`，
    // `ForgeSkillMigrator.SourceRelativePath` 单源）→ 迁移，不依赖产物（产物字节锁在 ForgeStagedArtifactTests）。
    // 本类无静态可变状态，只读文件 ⇒ 不挂 [Collection]。
    // ============================================================================================
    public sealed class ForgeSkillMigratorTests
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
        // 【标准分批 a · 2026-12-10：188a9f79… → a025e6b4…】本批是**第一个动 data 批**（spec §21 数据迁移红线调整）：
        // 唯一施工面 = 归档源库本身（conform + 253 锚点重表达）。锁仍在，只是钉到新字节——
        // 可重放性未降级：源 → 产物仍由 GateTool `migrate-forge-library` 字节复现（--check 绿），
        // 任何人改动源库而不同步产物，两条门都会红。
        // 标准分批 b（2026-12-10）：164 负分调值改源库值（源字节是可重放真源，改数据必换 md5）。
        // 积分-d 单 1a · D1（2026-12-10）：W04_A07a 补 `attack_charges="1"`（保「下一次弹反」次数语义）。
        // 锁仍住源头：旧 md5 → 新 md5 只跟着这次字节级原位插入走；源/产物两门仍同步互锁。
        // 积分-d 单 2 · ③（2026-12-10）：「全量 auto 回写」改的是 display_desc 文本（440 行），
        // 源字节必变（3e78c13d… → 5229a1ca…），产物同批重生成（migrate --check 绿）。
        // 描述补全收尾批 · 批 A（2026-12-10）：生成器修 §3 三处错位（引导真源 / 区域半径运行期链 / duration=0）
        // + §4 目标层（几何 177 行 / 武器硬门 94 行）⇒ auto 文本跟随重写（①25 行 → ②271 行）；
        // 源字节必变（5229a1ca… → bbf1e23a…），产物同批重生成（migrate --check 绿）。
        // 锁仍住源头：只跟这次 display_desc 回写走（回写是数据批，可重放性由 migrate --check 守）。
        // 描述补全收尾批 · 批 B ①（2026-12-10）：§5 payload 层（stat2 88 / max_stacks 7 / 转换次数 5 /
        // 光环半径 3 / stagger 41 / flat 2 / composition 1 / knockback 1）⇒ 144 行 auto 文本重写；
        // 源字节必变（bbf1e23a… → 30b41c16…），产物同批重生成（migrate --check 绿）。
        // 批 B ②（2026-12-10）：§6 delivery 层（drain 16 / tick 1 / trap 1 / dash 7 / 投射物造型+天降+命中半径+穿透 6）
        // ⇒ 31 行 auto 文本重写；源字节 bbf1e23a… → 30b41c16… → bc113506…（产物同批重生成，migrate --check 绿）。
        // 批 C ①（2026-12-10）：§7 trigger（empower 命中波及 3 / 岩石矿石 ×2 + 2 / 反击窗口时机+次数 2 /
        // 控控递减 2）+ §8 杂项（cleanse/heal/break/ally 各 1）⇒ 11 行 auto 文本重写；
        // 源字节 bc113506… → f1c495550372bb090b7872abf84167aa（产物同批重生成，migrate --check 绿）。
        // P3 瑕疵清账批（2026-12-10）：§4 三类措辞去重（heal/share 半径条件抑制 + composition 潮湿归并）
        // ⇒ 恰 3 行 auto 文本重写（W10_A07a / W17_A08a / W10_A09a）；源字节 f1c49555… → 4b2bcdc3…
        // （产物同批重生成，migrate --check 绿）。锁仍住源头：只跟这次 display_desc 回写走。
        // #23 死键删键批（2026-12-10，尘拍甲·删键）：W06_A03a apply_debuff 删 dead 键 mark_blast_flat=60
        // （DetonateMark 的 if(BlastScale>0)…else if(BlastFlat>0) 下 BlastScale=0.5 在场 ⇒ flat 不可达，零行为）；
        // 源字节 4b2bcdc3… → da5f5dc8…（产物同批重生成，migrate --check 绿；Q15 折算条件只认 value ⇒ scale=0.5 不变）。
        // 模块组装化批 B5a（2026-12-11）：源库 9 行改（万剑归宗 2 行组装成引导×投射物：载体 projectile +
        // channel_hold=1 + guide_orbit + count1/speed24/interval0.5，删 orbit_weapon_volley；生命链接 2 行 /
        // traversal 5 行删 handler）+ W01_A02a auto 文案跟随重写；
        // 源字节 da5f5dc8… → **af8c1629…**（产物同批重生成，migrate --check 绿；旧字节仍冻结在
        // dev/migration/golden/skill_baseline_v3_frozen.json 供 golden oracle 对照）。
                // legacy 退役批·R1a（a2 纯报废，2026-12-11）：v3 源库 57 行删 passive_condition.radius/duration +
        // 55 行真身 desc 重写 ⇒ 源字节 af8c1629… → **98d97de3…**（产物 v4 同批重生成，migrate --check 绿；
        // 冻结件仍 da5f5dc8… 字节未动，供 golden 对照（57 行登记为意图变更））。
        // legacy 退役批·R1b（主动 A11 重建 + §4.2 余下主动改写，2026-12-11）：v3 源库 28 行改
        // （inverse_target_scale 2 / pattern 5 / follow_caster 11 / refresh 2 / payload radius 3 搬 target_params /
        //  crowd 键 2 行 4 块 / flat 2 / mark 1 / W07 医域 targeting+amount/zone_duration），
        // 另有 4 条 desc_auto 行 display_desc 随参数回写（W06_A03a / W08_A01a / W08_A01b / W10_A07a）⇒
        // 源字节 98d97de3… → **fe4dd6c5…**（产物 v4 同批重生成，migrate --check 绿；冻结件 da5f5dc8… 仍未动）。
        // legacy 退役批·R3c（医域机制删 + desc 残债清账，2026-12-12）：`SkillHealZoneRules`/`HealZoneParams`/
        // 命中派生域整删（代码面），**数据面只回写 2 行 display_desc**（W10_A07a / W17_A06a 补「给友军」括注：
        // payload radius 键 R1b 已搬 target_params，heal 句的「同值才抑」触发键消失 ⇒ 生成器补 targeting 层回落）
        // ⇒ 源字节 fe4dd6c5… → **3c727468…**（产物 v4 同批重生成，migrate --check 绿；冻结件 da5f5dc8… 仍未动）。
        // C 平衡批 C1（2026-12-14，O-1=(a) 批准改源）：W04_P06a **1 行 1 字段** display_desc 订正
        //（「全存到下一击 / 下一击伤害 +18%」→「化入每一次出手 / 每次命中伤害 +18%」，O-8=N-a）⇒
        // 源字节 3c727468… → **faeb91bec7330d9ea5516a018441cbfe**（产物 v4 经 migrate-forge-library 同批重生，
        // 字节锁 ForgeStagedArtifactTests 绿；**冻结件 da5f5dc8… 仍未动**，golden 走意图变更登记集）。
        // D21 生命诀 B 方案（2026-12-17，尘批准·12 项堆叠链 F9）：v3 源 4 条 toggle.max_duration 0→10
        //（W01_A09b / W19_A09b / W02_A08a / W20_A08a）⇒ 源字节 faeb91be… → **ff94664348cb71a035676cdb537ea609**
        //（产物 v4 经 migrate-forge-library 同批重生；冻结件 da5f5dc8… 仍未动）。
        // D22/F10 万剑归宗蓄力齐放（2026-12-17，尘批准·12 项堆叠链 F10）：v3 源 2 条 delivery_params 加
        // charge_release="1"（W01_A02a / W19_A02a）+ W01_A02a auto 描述回写（desc_auto=true）⇒
        // 源字节 ff946643… → **84d4f7cbc8a5144bfa379156b9a55473**（产物 v4 经 migrate-forge-library 同批重生；冻结件 da5f5dc8… 仍未动）。
        // 区域跟随恢复批（zone-follow，2026-12-20）：v3 源 10 条 delivery_params 加 follow_caster="1"（W01_A05a / W03_A08a /
        // W05_A03a / W10_A05a~d / W11_A04a / W19_A05a / W21_A08a）+ 3 条 auto display_desc 回写 ⇒ 源字节
        // 84d4f7cb… → **9b10266700483ce8c9ebbcfeb0646b28**（产物 v4 经 migrate-forge-library 同批重生；冻结件 da5f5dc8… 仍未动）。
        // 荆棘领域改开关型（2026-12-21，尘拍板）：v3 源 W12_A09a 加 toggle 块（enabled=true / drain_per_sec=0 /
        // max_duration=0）+ display_desc 尾句改开关说法 ⇒ 源字节 9b102667… → **010793174d5be38e9faf948347052394**
        // （产物 v4 经 migrate-forge-library 同批重生；冻结件 da5f5dc8… 仍未动）。
        // 区域半径对齐 + 跟随施法者（2026-12-21，尘拍板）：v3 源 W12_A09a / W16_A08a 的 delivery_params 加
        // radius="8" + follow_caster="1"（instant+toggle 分支新增读这两键 → zone.radius / zone.follow_caster）
        // ⇒ 源字节 01079317… → **7ce2ee61c5e316b718d4aca66114a9f4**
        // （产物 v4 经 migrate-forge-library 同批重生；冻结件 da5f5dc8… 仍未动）。
        // 半径残留清理 + 描述补句（2026-12-21 第 2 轮，尘拍板）：v3 源 W12_A09a target_params.radius "10"→"8"
        // + W12_A09a / W16_A08a 两条 display_desc 尾句补「法阵跟随施法者移动。」
        // ⇒ 源字节 7ce2ee61… → c53986e54241a746d4dd866438b2eeb8
        // 赋能描述模板按 window_type 分支（2026-12-22）：v3 源 87 条 auto 赋能行 display_desc 回写新句式
        // ⇒ 源字节 c53986e5… → **c681cd2549309420abde160760c526b1**
        // 自动描述四条登记不修项（2026-12-22）：v3 源 5 条 auto 行（W04_A01a 冲撞 / W05_A05a 缺省武器门 /
        // W06_A03a dot 倍率 / W10_A06a·A08a 光环半径去重）display_desc 回写
        // ⇒ 源字节 c681cd25… → **b1265b01e2c56c26df411dd135750bc7**
        // （产物 v4 同批回写；冻结件 da5f5dc8… 仍未动）。
        // [规格同步 · 2026-12-22 位移距离全翻倍] v3 源 17 条 dash_move distance ×2
        // （6→12/7→14/8→16/10→20/12→24/15→30/25→50）+ 7 条 auto 与 7 条手写 desc 距离数字回写
        // ⇒ 源字节 b1265b01… → **26e4bf4bfdd6aa867d3b63c038b4d50b**
        // （产物 v4 同批重生 07c5a637… → 6d5a1969…；冻结件 da5f5dc8… 仍未动）。
        // [规格同步 · 2026-12-22 负分调值] v3 源 55 条负分内置技调值（甲组 36 删 stagger + scale 1.83→1.67；
        // 乙组 14 只动 scale；丙组 5 payload 数值 / 处决线 0.15→0.10）+ 44 条 auto 描述回写
        // ⇒ 源字节 26e4bf4b… → **b8cd7f2e77e3ce0f5e22b2473a4dbb16**（冻结件 da5f5dc8… 仍未动）。
        // [规格同步 · 2026-12-22 影袭描述对齐] W06_A01a 手写 display_desc「3.0 倍」→「3.75 倍」（对齐 payload scale 3.75），其余一字未改
        // ⇒ 源字节 b8cd7f2e… → **3a1ddeb564a9265f2588f8f59d4a1eb5**（冻结件 da5f5dc8… 仍未动）。
        // B19（2026-12-23）：v3 源 44 条手写 display_desc 回写 ⇒ 3a1ddeb564a9265f2588f8f59d4a1eb5 → f177af84d7ca168a1a8a5a00b780f48c
        // B24（2026-12-26）：damage_taken_pct 自动描述「受伤增幅」→「减伤」（v3 源 39 条 desc_auto 行 display_desc 回写）
        // ⇒ f177af84d7ca168a1a8a5a00b780f48c → 61239307eb27a52ac1a84398a62692b7（冻结件 da5f5dc8… 仍未动）
        // [规格同步 · 2026-12-24 槽位重排] v3 源 282 条 slot 重排 + 剑心诀 2 条 30→27 秒 + W01_A08b 描述回写
        // ⇒ 源字节 61239307… → **892593ccb2e2f22be8eec59aea264df4**（冻结件 da5f5dc8… 仍未动）。
        // [规格同步 · 2026-12-24 槽位重排·第 2 轮 被动保序映射] 被动 168 条改 7→1/8→2/9→3
        // ⇒ 源字节 892593cc… → **76cf2c3aaa48fad785b309756d7bc8fa**。
        // [规格同步 · 2026-12-25 组合拳批] v3 归档库字节随组合拳改动（主动 521 行 + 被动 504 行 + 描述回写；
        // 另 W01_A06a 的 v3 生成串按归档形态重写）⇒ 源 md5 76cf2c3a… → **2b6ace52d2f02899d234fc3dd127b4e2**。
        // [规格同步 · 2026-12-25 W22_P07a 差异化] v3 源 W22_P07a hp_regen 9.902 → stamina_regen 10.593 ＋ desc 回写
        // ⇒ 源 md5 2b6ace52… → **d96d64fe8399e6b1c5355abb02c95d14**。
        // [规格同步 · 2026-12-26 击杀节奏重设] v3 源 507 条主动 cd/cost_spirit 回填 + damage scale 重设 ⇒ 9e31e90e… → 2a8bae96…
        private const string OldLibraryMd5 = "eeb052549aef1ebba53a124d75db654e";

        // ---- M1 条数 / 身份 ----

        [Fact]
        public void M1_Staged_Keeps1082Defs_AndSkillIdSetBothWays()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            Assert.Equal(1562, oldDefs.Count);
            Assert.Equal(1562, staged.Count);
            Assert.Equal(578, report.ActiveDefs);
            Assert.Equal(984, report.PassiveDefs);

            var before = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < oldDefs.Count; i++) before.Add(oldDefs[i].StringOr("skill_id", ""));
            var after = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < staged.Count; i++) after.Add(staged[i].StringOr("skill_id", ""));

            Assert.Equal(before.Count, after.Count);
            foreach (string id in before) Assert.Contains(id, after);
            foreach (string id in after) Assert.Contains(id, before);
        }

        [Fact]
        public void M1_SkillIds_PassNormalizeStrict_AndKeepVariantSuffix()
        {
            // id 防线：禁改内置 id 形态、禁剥变体后缀（池清零风险）
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            for (int i = 0; i < staged.Count; i++)
            {
                string id = staged[i].StringOr("skill_id", "");
                Assert.True(SkillIdFormat.NormalizeStrict(id) != null, "内置 id 被改成会被 NormalizeStrict 认出的形态：" + id);
                Assert.Equal(SkillIdFormat.StripVariantSuffix(oldDefs[i].StringOr("skill_id", "")),
                             SkillIdFormat.StripVariantSuffix(id));
                Assert.Equal(oldDefs[i].StringOr("skill_id", ""), id);
            }
        }

        // ---- M2 逐类计数 + 语义等价（parse 后字段值相等，非字节相等） ----

        [Fact]
        public void M2_Counts_MatchSpecClasses()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            Assert.Equal(52, report.CountOf(ForgeMigrationCategories.TargetAlliesRadius));
            Assert.Equal(7, report.CountOf(ForgeMigrationCategories.TargetWorldTerrain));
            Assert.Equal(519, report.CountOf(ForgeMigrationCategories.TargetUnchanged));
            Assert.Equal(17, report.CountOf(ForgeMigrationCategories.DeliveryDashBlock));
            Assert.Equal(140, report.CountOf(ForgeMigrationCategories.TriggerEmpower));
            Assert.Equal(4, report.CountOf(ForgeMigrationCategories.TriggerReactiveWindow));
            Assert.Equal(2, report.CountOf(ForgeMigrationCategories.TriggerChannelHold));
            Assert.Equal(385, report.CountOf(ForgeMigrationCategories.TriggerInstant));
            Assert.Equal(4, report.CountOf(ForgeMigrationCategories.DeliveryLaunch));
            // 14 → 16（模块组装化批 B5a：万剑归宗 2 行由 legacy 无载体引导改成「作者载体 projectile + channel_hold=1」，
            // 走 ApplyProjectile ⇒ 投送形态计成 projectile；它们仍是 TriggerChannelHold（2 行不变））
            Assert.Equal(16, report.CountOf(ForgeMigrationCategories.DeliveryProjectile));
            Assert.Equal(984, report.CountOf(ForgeMigrationCategories.PassiveVerbatim));

            // toggle 52 → 53 条三向分流（M-A）：42 转 zone / 8 转窗口（2 时间 + 6 次数）/ 3 并入 zone
            // （荆棘领域改开关型：W12_A09a 入 instant+toggle ⇒ 41→42）
            Assert.Equal(42, report.CountOf(ForgeMigrationCategories.ToggleToZone));
            Assert.Equal(2, report.CountOf(ForgeMigrationCategories.ToggleToWindowTime));
            Assert.Equal(6, report.CountOf(ForgeMigrationCategories.ToggleToWindowCount));
            Assert.Equal(3, report.CountOf(ForgeMigrationCategories.ToggleMergedIntoZone));
            Assert.Equal(53, report.CountOf(ForgeMigrationCategories.ToggleToZone)
                             + report.CountOf(ForgeMigrationCategories.ToggleToWindowTime)
                             + report.CountOf(ForgeMigrationCategories.ToggleToWindowCount)
                             + report.CountOf(ForgeMigrationCategories.ToggleMergedIntoZone));

            // zone 总数 = 16 既有 + 42 toggle 新建 = 58；duration=0（无限）实 15 条（Q12 删 empower 8 后；
            // D21 生命诀 B 方案：W01_A09b / W19_A09b / W02_A08a / W20_A08a 四条 toggle.max_duration 0→10 ⇒ 18→14；
            // 荆棘领域改开关型：W12_A09a max_duration=0 ⇒ 14→15）
            Assert.Equal(58, report.CountOf(ForgeMigrationCategories.DeliveryZone));
            Assert.Equal(15, CountZoneDurationZero(staged));

            // 删除键计数（复审实核）
            // legacy 退役批·R1b（A8 甲案：源改写 ~28 行）：inverse_target_scale / refresh / follow_caster 三族
            // **键在源库已删** ⇒ 迁移器不再打删除标（refresh 2 → 0 / follow_caster 10 → 0）。
            // 退役批·R2b：inverse_target_scale **连类目常量一起删**（键面 + 迁移分支 + 标签全清），
            // 键面退役证据改由 M10_InverseTargetScale_FullyRetired（源+产物双侧零残留 + 迁移器零识别面）
            // 与 R1b 数据锁承担。
            Assert.Equal(113, report.CountOf(ForgeMigrationCategories.RemovedGcd));
            Assert.Equal(140, report.CountOf(ForgeMigrationCategories.RemovedRepeat));
            Assert.Equal(40, report.CountOf(ForgeMigrationCategories.RemovedDotInterval));
            Assert.Equal(0, report.CountOf(ForgeMigrationCategories.RemovedRefresh));
            Assert.Equal(10, report.CountOf(ForgeMigrationCategories.RemovedChannelBlock));
            // 区域跟随恢复批（zone-follow）：follow_caster=1 恢复现役 → delivery.zone.follow_caster="1"（10 条内置域技能）
            // 区域半径对齐 + 跟随施法者（2026-12-21）：W12_A09a / W16_A08a 两条 instant+toggle 行也带 follow_caster="1" ⇒ 10 → 12
            Assert.Equal(12, report.CountOf(ForgeMigrationCategories.FollowCasterRestored));

            // 片 4a-1 新增类别（规格 §1/§9/§12）
            Assert.Equal(3, report.CountOf(ForgeMigrationCategories.FinisherToExecute));
            Assert.Equal(76, report.CountOf(ForgeMigrationCategories.RemovedFinisherWindowEmpty));
            Assert.Equal(45, report.CountOf(ForgeMigrationCategories.ToggleOriginMarked));
            Assert.Equal(41, report.CountOf(ForgeMigrationCategories.EffectTimingOnCast));
            Assert.Equal(1, report.CountOf(ForgeMigrationCategories.FixW06A03aDotScale));
            // 片 B6-a（乙案 §15）：受击反击折算 counter_attack→damage，W01_A06a / W19_A06a 两行
            Assert.Equal(2, report.CountOf(ForgeMigrationCategories.ReactiveCounterToDamage));
        }

        [Fact]
        public void M2_PreservedKeys_AreSemanticallyEqual_PerDefinition()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            // 被层接管 / 映射 / 删除的键（其余键必须语义等价：parse 后字段值相等，非字节相等）
            var mapped = new HashSet<string>(StringComparer.Ordinal)
            {
                "targeting", "target_params", "delivery", "delivery_params", "payloads",
                "empower", "toggle", "channel", "mode", "trigger", "gcd", "def_version",
                // 片 4a-1：finisher_window 根系旧键被 effect.execute 块取代（逐条改动入 M10 锁）
                "finisher_window"
            };

            // 片 B6-a（乙案）：折算行的手写/自动文案两侧都必须变（desc_auto true→false / display_desc 改写）——
            // 行集从迁移报告取（单源），禁止在测试里再写一份 id 名单
            var reactiveFolded = new HashSet<string>(StringComparer.Ordinal);
            for (int c = 0; c < report.Changes.Count; c++)
            {
                if (report.Changes[c].Categories.Contains(ForgeMigrationCategories.ReactiveCounterToDamage))
                    reactiveFolded.Add(report.Changes[c].SkillId);
            }

            int checkedKeys = 0;
            for (int i = 0; i < oldDefs.Count; i++)
            {
                ForgeJsonValue o = oldDefs[i];
                ForgeJsonValue n = staged[i];
                string id = o.StringOr("skill_id", "");
                for (int k = 0; k < o.Members.Count; k++)
                {
                    string key = o.Members[k].Key;
                    if (mapped.Contains(key)) continue;
                    if (reactiveFolded.Contains(id)
                        && (string.Equals(key, "desc_auto", StringComparison.Ordinal)
                            || string.Equals(key, "display_desc", StringComparison.Ordinal)
                            || string.Equals(key, "dmg_scale", StringComparison.Ordinal))) continue;
                    // 引导行的 spirit_drain_per_sec 映射进 trigger（E5），其余 verbatim。
                    // B5a 起「引导」有两种编码：legacy `delivery=channel_hold`（无载体）与
                    // 「作者载体 + delivery_params.channel_hold=1」修饰键（万剑归宗 2 行）——两形都必须豁免。
                    if (string.Equals(key, "spirit_drain_per_sec", StringComparison.Ordinal)
                        && IsChannelRow(o)) continue;

                    ForgeJsonValue nv = n.Member(key);
                    Assert.True(nv != null, "定义 `" + id + "` 的保留键 `" + key + "` 丢失");
                    Assert.Equal(o.Members[k].Value.ToCanonicalText(), nv.ToCanonicalText());
                    checkedKeys++;
                }
            }
            Assert.True(checkedKeys > 20000, "保留键核对规模异常偏小：" + checkedKeys);
        }

        [Fact]
        public void M2_TargetParams_AreVerbatim_ExceptZoneRadiusSingleHome()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            for (int i = 0; i < oldDefs.Count; i++)
            {
                ForgeJsonValue o = oldDefs[i];
                ForgeJsonValue n = staged[i];
                if (string.Equals(o.StringOr("type", "active"), "passive", StringComparison.Ordinal)) continue;
                ForgeJsonValue otp = o.Member("target_params");
                ForgeJsonValue ntp = n.Member("target_params");
                Assert.True(ntp != null, "定义 `" + o.StringOr("skill_id", "") + "` 丢了 target_params");
                if (otp == null) continue;

                bool zone = string.Equals(n.Member("delivery").StringOr("kind", ""), "persistent_zone", StringComparison.Ordinal);
                for (int k = 0; k < otp.Members.Count; k++)
                {
                    string key = otp.Members[k].Key;
                    if (zone && string.Equals(key, "radius", StringComparison.Ordinal)) continue;
                    ForgeJsonValue nv = ntp.Member(key);
                    Assert.True(nv != null, "定义 `" + o.StringOr("skill_id", "") + "` 的 target_params." + key + " 丢失");
                    Assert.Equal(otp.Members[k].Value.ToCanonicalText(), nv.ToCanonicalText());
                }
            }
        }

        [Fact]
        public void M2_EffectBlocks_AreVerbatim_ExceptRegisteredChanges()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            for (int i = 0; i < oldDefs.Count; i++)
            {
                ForgeJsonValue o = oldDefs[i];
                ForgeJsonValue n = staged[i];
                string id = o.StringOr("skill_id", "");
                List<ForgeJsonValue> oldBlocks = Blocks(o);
                List<ForgeJsonValue> newBlocks = Blocks(n);

                for (int b = 0; b < oldBlocks.Count; b++)
                {
                    ForgeJsonValue ob = oldBlocks[b];
                    string kind = ob.StringOr("kind", "");
                    string opText = ParamsCanonical(ob);
                    if (string.Equals(id, "W15_A02a", StringComparison.Ordinal)
                        && string.Equals(kind, "damage", StringComparison.Ordinal))
                    {
                        // 官方修正逐条入报告：knockback 6 → 1
                        continue;
                    }
                    if (string.Equals(id, "W06_A03a", StringComparison.Ordinal)
                        && string.Equals(kind, "apply_debuff", StringComparison.Ordinal))
                    {
                        // 片 4a-1 Q15：毒刃 dot 块 value 6 → scale 0.5（逐条入报告 / M10 专锁）
                        continue;
                    }
                    if ((string.Equals(id, "W05_A02b", StringComparison.Ordinal)
                         || string.Equals(id, "W06_A07a", StringComparison.Ordinal))
                        && string.Equals(kind, "damage", StringComparison.Ordinal))
                    {
                        // 片 4a-1R（尘裁决二 / B2）：处决窗口并入**现有** damage 块（+execute/+hp_threshold、
                        // scale := multiplier 覆盖 1→2/3）——逐行入报告，形状由 M10R 专锁
                        continue;
                    }
                    if (string.Equals(kind, "apply_buff", StringComparison.Ordinal)
                        && ob.Member("params") != null
                        && string.Equals(ob.Member("params").StringOr("stat", ""), "counter_attack", StringComparison.Ordinal))
                    {
                        // 片 B6-a（乙案 §15）：两条受击反击的 counter_attack 固定值块被确定性删掉（换成 damage 块），
                        // 逐行入报告（reactive.counter_to_damage）——块形状由 oracle 新类目与 §15 锁共同守。
                        continue;
                    }

                    bool found = false;
                    for (int k = 0; k < newBlocks.Count; k++)
                    {
                        if (!string.Equals(newBlocks[k].StringOr("kind", ""), kind, StringComparison.Ordinal)) continue;
                        if (string.Equals(ParamsCanonical(newBlocks[k]), opText, StringComparison.Ordinal))
                        {
                            found = true;
                            break;
                        }
                    }
                    Assert.True(found, "定义 `" + id + "` 的 " + kind + " 效果块参数漂移（params="
                                       + (ob.Member("params") == null ? "null" : ob.Member("params").ToJson()) + "）");
                }
            }
        }

        [Fact]
        public void M2_ZoneTiming_PerTickOnlyOnDamageAndHeal_AndTrapFiresOnce()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            int perTickBlocks = 0;
            for (int i = 0; i < staged.Count; i++)
            {
                ForgeJsonValue n = staged[i];
                ForgeJsonValue dlv = n.Member("delivery");
                if (dlv == null || !string.Equals(dlv.StringOr("kind", ""), "persistent_zone", StringComparison.Ordinal)) continue;
                bool trap = string.Equals(dlv.Member("zone").StringOr("trigger_on_enter", "zone"), "trap", StringComparison.Ordinal);
                List<ForgeJsonValue> blocks = Blocks(n);
                for (int b = 0; b < blocks.Count; b++)
                {
                    bool isPerTick = string.Equals(blocks[b].StringOr("timing", "on_cast"), "per_tick", StringComparison.Ordinal);
                    if (!isPerTick) continue;
                    perTickBlocks++;
                    string kind = blocks[b].StringOr("kind", "");
                    Assert.True(kind == "damage" || kind == "heal_resource", "per_tick 只许 damage/heal_resource，实际 " + kind);
                    Assert.False(trap, "trap 投送不得用 per_tick（引爆一次）");
                }
            }
            Assert.Equal(10, perTickBlocks); // 9 条 damage 块 + W05_A03a 的 heal 块（trap 行 W07_A07a 走 on_cast）

            // trap 行显式锁
            ForgeJsonValue trapRow = Find(staged, "W07_A07a");
            Assert.Equal("trap", trapRow.Member("delivery").Member("zone").StringOr("trigger_on_enter", "zone"));
            List<ForgeJsonValue> trapBlocks = Blocks(trapRow);
            for (int b = 0; b < trapBlocks.Count; b++)
            {
                Assert.Equal("on_cast", trapBlocks[b].StringOr("timing", "on_cast"));
            }
        }

        [Fact]
        public void M2_W05A03a_DrainHpFive_AndHealPerTick()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            ForgeJsonValue row = Find(staged, "W05_A03a");
            ForgeJsonValue zone = row.Member("delivery").Member("zone");
            // [规格同步 · 2026-12-26 恢复持续扣魂] 恢复 toggle.drain_per_sec=6（hp）⇒ 落 drain_hp_pct=5
            Assert.Equal(5, row.Member("delivery").Member("zone").NumberOr("drain_hp_pct", 0));
            Assert.Equal(12, zone.NumberOr("duration", 0));                                  // zone duration 优先（toggle 12.0 同值）
            int healPerTick = 0;
            List<ForgeJsonValue> blocks = Blocks(row);
            for (int b = 0; b < blocks.Count; b++)
            {
                if (string.Equals(blocks[b].StringOr("kind", ""), "heal_resource", StringComparison.Ordinal)
                    && string.Equals(blocks[b].StringOr("timing", "on_cast"), "per_tick", StringComparison.Ordinal)) healPerTick++;
            }
            Assert.Equal(1, healPerTick);
        }

        [Fact]
        public void M2_Q12_EmpowerToggleRows_GetTimeOrCountWindow20()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            string[] timeRows = { "W02_A05a", "W20_A05a" };
            for (int i = 0; i < timeRows.Length; i++)
            {
                ForgeJsonValue t = Find(staged, timeRows[i]).Member("trigger");
                Assert.Equal(ForgeModelDefaults.TriggerWindowType, t.StringOr("window_type", ForgeModelDefaults.TriggerWindowType));
                Assert.Equal(20, t.NumberOr("window_time", 0));
                Assert.False(Find(staged, timeRows[i]).Has("toggle"), "toggle 块必须删除");
            }

            string[] countRows = { "W03_A01a", "W21_A01a", "W03_A03a", "W21_A03a", "W04_A03a", "W05_A05a" };
            for (int i = 0; i < countRows.Length; i++)
            {
                ForgeJsonValue t = Find(staged, countRows[i]).Member("trigger");
                Assert.Equal("count", t.StringOr("window_type", ""));
                Assert.Equal(20, t.NumberOr("window_count", 0));
            }
        }

        [Fact]
        public void M2_LaunchRows_GetProjectileDeliveryWithLegacyDefaultsExplicit()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            string[] rows = { "W01_A01a", "W01_A01b", "W19_A01a", "W19_A01b" };
            for (int i = 0; i < rows.Length; i++)
            {
                ForgeJsonValue row = Find(staged, rows[i]);
                ForgeJsonValue dlv = row.Member("delivery");
                Assert.Equal("projectile", dlv.StringOr("kind", ""));
                ForgeJsonValue prj = dlv.Member("projectile");
                Assert.Equal(1.2, prj.NumberOr("hit_radius", 0)); // 老缺省 1.2（新缺省 1.3 会漂移判定）
                Assert.True(prj.BoolOr("pierce", false), "launch 必须显式补 pierce=1（否则丢贯穿）");
                Assert.Equal(20, prj.NumberOr("speed", 0));

                List<ForgeJsonValue> blocks = Blocks(row);
                Assert.Single(blocks);
                Assert.Equal("damage", blocks[0].StringOr("kind", ""));
            }
        }

        [Fact]
        public void M2_W15A02a_KnockbackFixedToOne()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            List<ForgeJsonValue> blocks = Blocks(Find(staged, "W15_A02a"));
            Assert.Single(blocks);
            Assert.Equal(1, blocks[0].Member("params").NumberOr("knockback", 0));
        }

        [Fact]
        public void M2_AlliesRadius_BecomesEnemyCircleSelfWithFriendlyFilter()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            for (int i = 0; i < oldDefs.Count; i++)
            {
                if (!string.Equals(oldDefs[i].StringOr("targeting", ""), "allies_radius", StringComparison.Ordinal)) continue;
                ForgeJsonValue n = staged[i];
                Assert.Equal("enemy_circle_self", n.StringOr("targeting", ""));
                Assert.Equal("friendly", n.Member("target_params").StringOr("creature_filter", ""));
            }
        }

        // ---- M3 稀疏形态（staged 文本层） ----

        [Fact]
        public void M3_StagedText_IsSingleLine_AndRootKeysOrdinal()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            string stagedText;
            Assert.True(TryRun(out oldDefs, out staged, out report, out stagedText));

            Assert.DoesNotContain("\r", stagedText);
            Assert.DoesNotContain("\n", stagedText);
            Assert.StartsWith("{\"skills\":[", stagedText);
            Assert.EndsWith("\"version\":2}", stagedText);

            for (int i = 0; i < staged.Count; i++)
            {
                List<string> keys = staged[i].MemberKeys();
                for (int k = 1; k < keys.Count; k++)
                {
                    Assert.True(string.CompareOrdinal(keys[k - 1], keys[k]) < 0,
                        "定义 " + staged[i].StringOr("skill_id", "?") + " 根层键序非 Ordinal 升序：" + keys[k - 1] + " → " + keys[k]);
                }
            }
        }

        [Fact]
        public void M3_VerbatimNestedObjects_KeepDeclarationOrder()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            // 现役库有 94 个嵌套对象并非 Ordinal 升序（empower/delivery_params/params 等），
            // verbatim 策略要求这些保留子树的键序**原样**——抽查 W02_A05a 的 dot params。
            ForgeJsonValue dot = Blocks(Find(staged, "W02_A05a"))[0];
            Assert.Equal(new List<string> { "scale", "type", "duration" }, dot.Member("params").MemberKeys());
        }

        // ---- M4 幂等 / 回退 ----

        [Fact]
        public void M4_SecondRun_IsByteIdentical()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            string first;
            Assert.True(TryRun(out oldDefs, out staged, out report, out first));

            string second;
            ForgeMigrationReport report2;
            string error;
            Assert.True(ForgeSkillMigrator.TryMigrateLibrary(first, out second, out report2, out error), error);
            Assert.Equal(first, second);
            Assert.Equal(1562, report2.UnchangedDefs);
            Assert.Empty(report2.Changes);
        }

        [Fact]
        public void M4_FailedMigration_RollsBackWithoutTouchingSource()
        {
            // 一条不合法的定义（delivery=multi_hit 已删枚举）⇒ 整库拒迁、不出文本、源树一棵不动
            var lib = ForgeJsonValue.NewObject();
            lib.SetNumber("version", 1);
            var skills = ForgeJsonValue.NewArray();
            ForgeJsonValue good;
            ForgeJsonValue bad;
            BuildLegacyActive("W98_A01a", "instant", out good);
            BuildLegacyActive("W98_A02a", "multi_hit", out bad);
            skills.ArrayAdd(good);
            skills.ArrayAdd(bad);
            lib.Set("skills", skills);
            string source = lib.ToJson();
            string before = lib.ToCanonicalText();

            string staged;
            ForgeMigrationReport report;
            string error;
            Assert.False(ForgeSkillMigrator.TryMigrateLibrary(source, out staged, out report, out error));
            Assert.Null(staged);
            Assert.Null(report);
            Assert.Contains("W98_A02a", error);
            Assert.Equal(before, lib.ToCanonicalText()); // 克隆步进：源树未被改
        }

        [Fact]
        public void M4_UnknownSourceDefVersion_IsRejected()
        {
            ForgeJsonValue node;
            BuildLegacyActive("W98_A03a", "instant", out node);
            node.SetNumber("def_version", 9);

            ForgeJsonValue migrated;
            ForgeMigrationChange change;
            string error;
            // 9 ≥ 4 ⇒ 视为已是新模型（幂等直通）——不得被误判成源版本
            Assert.True(ForgeSkillMigrator.TryMigrateDefinition(node, out migrated, out change, out error), error);
            Assert.Null(change);

            node.SetNumber("def_version", 0);
            Assert.False(ForgeSkillMigrator.TryMigrateDefinition(node, out migrated, out change, out error));
            Assert.Contains("def_version", error);
        }

        // ---- M5 老库零改动 / 指纹输入集 ----

        [Fact]
        public void M5_OldLibraryBytes_AreUnchanged()
        {
            // 归档源（老 v3 库）字节绝不因搬库变化：可重放性建立在这份字节上。
            string path = Path.Combine(RepoRoot(), ForgeSkillMigrator.SourceRelativePath.Replace('/', Path.DirectorySeparatorChar));
            byte[] bytes = File.ReadAllBytes(path);
            string md5;
            using (var sha = MD5.Create())
            {
                md5 = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            }
            Assert.Equal(OldLibraryMd5, md5);

            // 片 4a-2 搬库翻面：指纹输入集必须是 v4 随包库（源只在仓库里，不进包/不进指纹）
            string inputs = string.Join(",", CoreTableCatalog.BuiltinLibraryFiles);
            Assert.Contains("skill_baseline_v4", inputs);
            Assert.DoesNotContain("skill_baseline_v3", inputs);
            // 产物落点必须就是随包库本身（搬库后源/产物同在一个仓库，错位就会“生成一份、发另一份”）
            Assert.Equal(CoreTableCatalog.BuiltinLibraryFiles[0], Path.GetFileName(ForgeSkillMigrator.StagedRelativePath));
        }

        // ---- M6 枚举闭集（staged 实际值） ----

        [Fact]
        public void M6_StagedKinds_AreInsideClosedSets_AndWorldTerrainIsTheOnlyHidden()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            int hiddenTargets = 0;
            for (int i = 0; i < staged.Count; i++)
            {
                ForgeJsonValue n = staged[i];
                if (string.Equals(n.StringOr("type", "active"), "passive", StringComparison.Ordinal)) continue;

                string targetWire = n.StringOr("targeting", "");
                ForgeTargeting targeting;
                if (ForgeModelVocabulary.TryParseTargeting(targetWire, out targeting)) { }
                else
                {
                    Assert.True(ForgeModelVocabulary.IsHiddenTargeting(targetWire), "未知目标值：" + targetWire);
                    hiddenTargets++;
                }

                ForgeTrigger trigger;
                Assert.True(ForgeModelVocabulary.TryParseTrigger(n.Member("trigger").StringOr("kind", ""), out trigger));
                ForgeDelivery delivery;
                Assert.True(ForgeModelVocabulary.TryParseDelivery(n.Member("delivery").StringOr("kind", ""), out delivery));

                // 形态子块只能出现在对应 kind 上（22 通矩阵的执行面口径）
                if (delivery == ForgeDelivery.Projectile) Assert.NotNull(n.Member("delivery").Member("projectile"));
                if (delivery == ForgeDelivery.PersistentZone) Assert.NotNull(n.Member("delivery").Member("zone"));
                if (delivery == ForgeDelivery.Instant)
                {
                    Assert.Null(n.Member("delivery").Member("projectile"));
                    Assert.Null(n.Member("delivery").Member("zone"));
                }
            }
            Assert.Equal(7, hiddenTargets);
        }

        [Fact]
        public void M6_WorldTerrainRows_KeepTargetingAndParamsVerbatim()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            string[] rows = { "W15_A06a", "W16_A03a", "W16_A04a", "W16_A10a", "W17_A03a", "W17_A04a", "W17_A09a" };
            for (int i = 0; i < rows.Length; i++)
            {
                ForgeJsonValue o = Find(oldDefs, rows[i]);
                ForgeJsonValue n = Find(staged, rows[i]);
                Assert.Equal("world_terrain", n.StringOr("targeting", ""));
                ForgeJsonValue otp = o.Member("target_params");
                ForgeJsonValue ntp = n.Member("target_params");
                if (otp == null) { Assert.Null(ntp); continue; }
                Assert.Equal(otp.ToCanonicalText(), ntp.ToCanonicalText());
            }
        }

        [Fact]
        public void M6_ProjectileShapes_ExistInShapeCatalog()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            int shaped = 0;
            for (int i = 0; i < staged.Count; i++)
            {
                ForgeJsonValue dlv = staged[i].Member("delivery");
                if (dlv == null || !string.Equals(dlv.StringOr("kind", ""), "projectile", StringComparison.Ordinal)) continue;
                ForgeJsonValue prj = dlv.Member("projectile");
                if (prj == null || !prj.Has("shape")) continue;
                string kind = prj.StringOr("shape_kind", ForgeModelDefaults.ProjectileShapeKind);
                string wire = prj.StringOr("shape", "");
                bool found = false;
                var entries = ForgeShapeCatalog.OfKind(kind);
                for (int k = 0; k < entries.Count; k++)
                {
                    if (string.Equals(entries[k].Wire, wire, StringComparison.Ordinal)) { found = true; break; }
                }
                Assert.True(found, "造型 " + kind + "/" + wire + " 不在片 2 造型目录内（"
                                    + staged[i].StringOr("skill_id", "") + "）");
                shaped++;
            }
            Assert.Equal(10, shaped); // 9 条 weapon_prefab + 1 条 prefab（W18_A03a）；其余 4 条走缺省月牙省键
        }

        // ---- M7 版本 ----

        [Fact]
        public void M7_Versions_LibraryTwo_DefsFour_DefVersionSeedUntouched()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            string stagedText;
            Assert.True(TryRun(out oldDefs, out staged, out report, out stagedText));

            Assert.EndsWith("\"version\":2}", stagedText);
            Assert.Equal(2, ForgeSkillMigrator.StagedLibraryVersion);
            // 片 4a-2 搬库才翻库版本（M7）：两处常量必须同值，但**不抬定义版本**
            Assert.Equal(ForgeSkillMigrator.StagedLibraryVersion, SkillForgeLibraryCodec.CurrentVersion);
            Assert.Equal(3, SkillDefV3Migrator.CurrentDefVersion);    // C9：模板种子口径不动（不抬 4）

            for (int i = 0; i < staged.Count; i++)
            {
                Assert.Equal(4, staged[i].IntOr("def_version", 0));
            }
            Assert.Equal(4, ForgeSkillMigrator.TargetDefVersion);
        }

        // ---- M8 禁降型链（源码锁） ----

        [Fact]
        public void M8_NewSources_NeverReferenceDowncastOrShallowCopy()
        {
            string root = RepoRoot();
            string[] files =
            {
                Path.Combine(root, "src", "Core", "ForgeSkillModel.cs"),
                Path.Combine(root, "src", "Core", "ForgeSkillJson.cs"),
                Path.Combine(root, "src", "Core", "ForgeSkillMigrator.cs")
            };
            for (int i = 0; i < files.Length; i++)
            {
                Assert.True(File.Exists(files[i]), "缺少文件: " + files[i]);
                string text = File.ReadAllText(files[i], Utf8NoBom);
                Assert.DoesNotContain("SkillDefV3Downcast", text);
                Assert.DoesNotContain("ShallowCopy", text);
            }
        }

        // ---- M9 窗口语义双锁（R1 改判，M-B） ----

        [Fact]
        public void M9_NewModelSemantics_ZeroCountMeansUnlimited_IsExpressible()
        {
            // ① 新模型语义规则：window_count=0 = 不限（用户工坊新写面；片 1 值域 0~20 允许 0）
            var rows = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerTrigger);
            ForgeFieldMeta meta = null;
            for (int i = 0; i < rows.Count; i++)
            {
                if (string.Equals(rows[i].Field, "window_count", StringComparison.Ordinal)) { meta = rows[i]; break; }
            }
            Assert.NotNull(meta);
            Assert.NotNull(meta.Min);
            Assert.Equal(0f, meta.Min.Value); // 允许写 0

            // 模型侧把它当合法值读（不抛、不当非法）
            var trigger = new ForgeTriggerLayer();
            trigger.Kind = ForgeTrigger.Empower;
            trigger.Params.SetString("window_type", "count");
            trigger.Params.SetNumber("window_count", 0);
            Assert.Equal(0, trigger.Params.NumberOr("window_count", -1));
        }

        [Fact]
        public void M9_StagedHasNoCountTypeRowWithZeroWindow()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            int offenders = 0;
            int countRows = 0;
            for (int i = 0; i < staged.Count; i++)
            {
                ForgeJsonValue trigger = staged[i].Member("trigger");
                if (trigger == null) continue;
                if (!string.Equals(trigger.StringOr("kind", ""), "empower", StringComparison.Ordinal)) continue;
                if (!string.Equals(trigger.StringOr("window_type", ForgeModelDefaults.TriggerWindowType), "count", StringComparison.Ordinal)) continue;
                countRows++;
                if (trigger.NumberOr("window_count", ForgeModelDefaults.TriggerWindowCount) <= 0) offenders++;
            }
            Assert.Equal(114, countRows);   // 108 既有 count 行 + Q12 的 6 条 either→count
            Assert.Equal(0, offenders);     // Q12 后库内无「不限窗口」行（YEmpowerUnlimitedWindow 归零）
        }

        // ---- 报告：desc 影响列与确定性 ----

        [Fact]
        public void Report_FlagsTheElevenDescDriftRows_AndIsDeterministic()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            string[] m7 =
            {
                "W03_A03a", "W04_A03a", "W20_A05a", "W21_A01a", "W21_A03a", "W16_A03a",
                "W16_A04a", "W16_A08a", "W19_A05a", "W11_A04a", "W11_A03b"
            };
            var flagged = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < report.Changes.Count; i++)
            {
                if (report.Changes[i].DescAffected) flagged.Add(report.Changes[i].SkillId);
            }
            for (int i = 0; i < m7.Length; i++)
            {
                Assert.Contains(m7[i], flagged);
            }

            string md1 = report.BuildMarkdown();
            string md2 = report.BuildMarkdown();
            Assert.Equal(md1, md2);
            Assert.Contains("## 2. 逐类计数", md1);
            Assert.Contains("## 3. 批次溯源", md1);
            Assert.Contains("## 4. 逐条变更清单", md1);
            Assert.Contains("desc 影响", md1);
            // 报告计数与逐行列必须同源于 change.DescAffected（D1：曾误用「只看类别」的同结论函数）
            Assert.Contains("本批共 **" + flagged.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + "** 条", md1);
            // 禁时间戳：报告里不得出现年份（生成确定性）
            Assert.DoesNotContain("2026-", md1);
            Assert.DoesNotContain("2025-", md1);
        }

        /// <summary>
        /// D1 反例（能真正区分两种写法）：同一条机制被改的「开关型」行，`desc_auto=true`（自动生成文案）
        /// ⇒ **不算 desc 影响**（列值「否」），而它的 `desc_auto=false` 孪生行 ⇒ 「是」。
        /// 现有 11 条 m7 恰好全 `desc_auto=false`，所以「只看类别」与「只看 DescAffected」同结论，拓不住 bug。
        /// </summary>
        [Fact]
        public void Report_DescColumn_ReadsDescAffected_NotJustCategoryScan()
        {
            ForgeJsonValue auto;
            ForgeJsonValue manual;
            BuildLegacyToggleRow("W98_A01a", true, out auto);
            BuildLegacyToggleRow("W98_A02a", false, out manual);

            var lib = ForgeJsonValue.NewObject();
            lib.SetNumber("version", 1);
            var skills = ForgeJsonValue.NewArray();
            skills.ArrayAdd(auto);
            skills.ArrayAdd(manual);
            lib.Set("skills", skills);

            string staged;
            ForgeMigrationReport report;
            string error;
            Assert.True(ForgeSkillMigrator.TryMigrateLibrary(lib.ToJson(), out staged, out report, out error), error);

            // 两条都命中敏感类别（toggle.to_zone）——只看类别分不开它们，只看 DescAffected 才分得开
            ForgeMigrationChange autoChange = FindChange(report, "W98_A01a");
            ForgeMigrationChange manualChange = FindChange(report, "W98_A02a");
            Assert.Contains(ForgeMigrationCategories.ToggleToZone, autoChange.Categories);
            Assert.Contains(ForgeMigrationCategories.ToggleToZone, manualChange.Categories);
            Assert.True(ForgeMigrationReport.IsDescAffected(autoChange), "类别层面两条都必须算敏感（否则本用例拓不住 D1）");
            Assert.True(ForgeMigrationReport.IsDescAffected(manualChange));

            Assert.False(autoChange.DescAffected, "desc_auto=true ⇒ 文案自动生成，不算 desc 影响");
            Assert.True(manualChange.DescAffected, "desc_auto=false ⇒ 手写文案需入片 4 同步批");

            string md = report.BuildMarkdown();
            Assert.EndsWith("| 否 |", RowOf(md, "W98_A01a"));
            Assert.EndsWith("| 是 |", RowOf(md, "W98_A02a"));
            Assert.Contains("本批共 **1** 条", md);
        }

        // ============================================================================================
        // M10 片 4a-1R：处决并入 damage 块属性 / toggle_origin 标记 / 显式 on_cast / 反比缩放删 / 毒刃 dot 折算
        // ============================================================================================

        [Fact]
        public void M10R_FinisherWindow_ToDamageExecuteAttribute_ThreeRows_PerRowValuesPreserved()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            // 1) 全库 finisher_window 根系键归零（79 条 = 3 转换 + 76 空块删）
            int leftover = 0;
            for (int i = 0; i < staged.Count; i++) if (staged[i].Has("finisher_window")) leftover++;
            Assert.Equal(0, leftover);
            Assert.Equal(3, report.CountOf(ForgeMigrationCategories.FinisherToExecute));
            Assert.Equal(76, report.CountOf(ForgeMigrationCategories.RemovedFinisherWindowEmpty));

            // 2) 全库再无 execute **块**（尘裁决二：处决不设独立块；kind 闭集 11 值）
            int executeKindBlocks = 0;
            for (int i = 0; i < staged.Count; i++)
            {
                List<ForgeJsonValue> all = Blocks(staged[i]);
                for (int b = 0; b < all.Count; b++)
                {
                    if (string.Equals(all[b].StringOr("kind", ""), "execute", StringComparison.Ordinal)) executeKindBlocks++;
                }
            }
            Assert.Equal(0, executeKindBlocks);

            // 3) 3 条各有一个 execute=1 的 damage 块，**逐行保值**（禁归一到 meta 默认：W06_A07a hp 0.15 / scale 3）
            string[] rows = { "W05_A02a", "W05_A02b", "W06_A07a" };
            // 标准分批 a（2026-12-10）：W05_A02a conform 0.3 → 0.1（群体治理帽）。
            // 标准分批 b（2026-12-10）：处决两行调值（W05_A02b 2/0.3 → 1.5/0.15、W06_A07a 3/0.15 → 2/0.1）。
            // [规格同步 · 2026-12-22 负分调值] W05_A02b 处决线 0.15 → 0.10（三行现在同为 0.1）
            double[] hp = { 0.1, 0.1, 0.1 };
            double[] mult = { 2.0, 1.5, 2.0 };
            int[] blockCounts = { 1, 1, 2 };   // W05_A02a = marker 块（原 execute 块），W06_A07a = damage + apply_debuff
            for (int r = 0; r < rows.Length; r++)
            {
                List<ForgeJsonValue> blocks = Blocks(Find(staged, rows[r]));
                Assert.Equal(blockCounts[r], blocks.Count);
                ForgeJsonValue execute = null;
                for (int b = 0; b < blocks.Count; b++)
                {
                    if (!string.Equals(blocks[b].StringOr("kind", ""), "damage", StringComparison.Ordinal)) continue;
                    if (blocks[b].Member("params") != null && blocks[b].Member("params").Has("execute")) execute = blocks[b];
                }
                Assert.True(execute != null, "定义 `" + rows[r] + "` 缺 execute=1 的 damage 块");
                ForgeJsonValue prms = execute.Member("params");
                Assert.NotNull(prms);
                Assert.Equal("1", prms.StringOr("execute", ""));
                Assert.Equal(hp[r], prms.NumberOr("hp_threshold", -1));
                // B2：倍数承载在 damage.scale 上（适配器出料钉 1 中性，A1 乙案）
                Assert.Equal(mult[r], prms.NumberOr("scale", -1));
                // v4 参数一律字符串（与既有 payload params 同口径）；trigger/cost/multiplier 旧键禁回潮
                Assert.False(prms.Has("multiplier"), "旧 execute.multiplier 键必须退役（改住 scale）");
                Assert.False(prms.Has("trigger"));
                Assert.False(prms.Has("cost"));
            }

            // 4) W05_A02a marker 块（B7）：timing 显式 on_cast + type slash（运行期可省但给值，v3 编译要求 type）
            List<ForgeJsonValue> markBlocks = Blocks(Find(staged, "W05_A02a"));
            Assert.Single(markBlocks);
            Assert.Equal("on_cast", markBlocks[0].StringOr("timing", ""));
            Assert.Equal("slash", markBlocks[0].Member("params").StringOr("type", ""));
        }

        [Fact]
        public void M10_ToggleOrigin_45Rows_35SpawnPlus9HookPlusThorns_And8EmpowerRowsHaveNoZone()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            int marked = 0;
            for (int i = 0; i < staged.Count; i++)
            {
                ForgeJsonValue dlv = staged[i].Member("delivery");
                if (dlv == null) continue;
                ForgeJsonValue zone = dlv.Member("zone");
                if (zone == null) continue;
                if (!zone.Has("toggle_origin")) continue;
                marked++;
                Assert.Equal("1", zone.StringOr("toggle_origin", ""));
                Assert.True(string.Equals(dlv.StringOr("kind", ""), "persistent_zone", StringComparison.Ordinal),
                    "toggle_origin 只能出现在 zone 层；" + staged[i].StringOr("skill_id", ""));
            }
            Assert.Equal(45, marked); // 35 Spawn + 9 钩子（9 ⊂ 53，重复计数已扣）+ 1 荆棘领域（W12_A09a 改开关型）

            // 9 条钩子行（A9 独占钩子集）必在 44 内
            string[] hookRows =
            {
                "W13_A01a", "W13_A04a", "W13_A09a",
                "W16_A01a", "W16_A03a", "W16_A04a", "W16_A05a", "W16_A06a", "W16_A07a"
            };
            for (int i = 0; i < hookRows.Length; i++)
            {
                ForgeJsonValue zone = Find(staged, hookRows[i]).Member("delivery").Member("zone");
                Assert.True(string.Equals(zone.StringOr("toggle_origin", ""), "1", StringComparison.Ordinal),
                    "钩子行缺 toggle_origin：" + hookRows[i]);
            }

            // 8 条 empower+toggle 行：无 zone 层 ⇒ 不写标记（登记无域活性）
            string[] empowerRows =
            {
                "W02_A05a", "W20_A05a", "W03_A01a", "W21_A01a", "W03_A03a", "W21_A03a", "W04_A03a", "W05_A05a"
            };
            for (int i = 0; i < empowerRows.Length; i++)
            {
                ForgeJsonValue dlv = Find(staged, empowerRows[i]).Member("delivery");
                Assert.Equal("instant", dlv.StringOr("kind", ""));
                Assert.Null(dlv.Member("zone"));
            }
        }

        [Fact]
        public void M10_OnCastTiming_50Blocks_ExplicitJsonKey_On41Rows()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            // 41 迁移行（zone.toggle_origin="1"）的 49 个非 damage/heal ON 块：以 **JSON 键存在**为准
            int onCastBlocks = 0;
            var rows = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < staged.Count; i++)
            {
                ForgeJsonValue zone = staged[i].Member("delivery") == null ? null : staged[i].Member("delivery").Member("zone");
                if (zone == null || !zone.Has("toggle_origin")) continue;
                // 只有原 instant+toggle 行（41 条）属 A6 强制写键集；原 3 条 zone+toggle 行的块走全局缺省
                if (!string.Equals(oldDefs[i].StringOr("delivery", ""), "instant", StringComparison.Ordinal)) continue;
                List<ForgeJsonValue> blocks = Blocks(staged[i]);
                for (int b = 0; b < blocks.Count; b++)
                {
                    string kind = blocks[b].StringOr("kind", "");
                    if (string.Equals(kind, "damage", StringComparison.Ordinal)
                        || string.Equals(kind, "heal_resource", StringComparison.Ordinal)) continue;
                    // execute 块不走时机分派（声明式 no-op，窗口经 Extras 求值）⇒ 不在 49 计数内
                    if (string.Equals(kind, "execute", StringComparison.Ordinal)) continue;
                    Assert.True(blocks[b].Has("timing"), "迁移行非 damage/heal 块缺显式 timing 键："
                        + staged[i].StringOr("skill_id", "") + " / " + kind);
                    Assert.Equal("on_cast", blocks[b].StringOr("timing", ""));
                    onCastBlocks++;
                    rows.Add(staged[i].StringOr("skill_id", ""));
                }
            }
            Assert.Equal(50, onCastBlocks);
            Assert.Equal(41, rows.Count); // 42 迁移行中 W05_A02a 零 ON 块
            Assert.Equal(41, report.CountOf(ForgeMigrationCategories.EffectTimingOnCast));

            // trap 行（W07_A07a）两块同样显式 on_cast（C-new-1：报告/产物一致）；全库显式 on_cast 块 52
            // （片 4a-1R：W05_A02a 的处决 marker 块是 damage 块，显式写键 on_cast ⇒ 51 → 52）
            List<ForgeJsonValue> trapBlocks = Blocks(Find(staged, "W07_A07a"));
            Assert.Equal(2, trapBlocks.Count);
            for (int b = 0; b < trapBlocks.Count; b++)
            {
                Assert.True(trapBlocks[b].Has("timing"));
                Assert.Equal("on_cast", trapBlocks[b].StringOr("timing", ""));
            }
            int allExplicit = 0;
            for (int i = 0; i < staged.Count; i++)
            {
                List<ForgeJsonValue> blocks = Blocks(staged[i]);
                for (int b = 0; b < blocks.Count; b++)
                {
                    if (string.Equals(blocks[b].StringOr("timing", ""), "on_cast", StringComparison.Ordinal)) allExplicit++;
                }
            }
            Assert.Equal(53, allExplicit);

            // 缺省契约束集：zone 行无 timing 键的块 = 6 行 7 块
            int noTimingBlocks = 0;
            var noTimingRows = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < staged.Count; i++)
            {
                ForgeJsonValue dlv = staged[i].Member("delivery");
                if (dlv == null || !string.Equals(dlv.StringOr("kind", ""), "persistent_zone", StringComparison.Ordinal)) continue;
                List<ForgeJsonValue> blocks = Blocks(staged[i]);
                for (int b = 0; b < blocks.Count; b++)
                {
                    if (blocks[b].Has("timing")) continue;
                    noTimingBlocks++;
                    noTimingRows.Add(staged[i].StringOr("skill_id", ""));
                }
            }
            Assert.Equal(7, noTimingBlocks);
            Assert.Equal(6, noTimingRows.Count);
        }

        [Fact]
        public void M10_InverseTargetScale_FullyRetired_NoKeyAnywhere_AndMigratorBranchGone()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            // legacy 退役批·R1b（A8 甲案源改写）：键已**从源库删除**；退役批·R2b 再把迁移器退役支与
            // removed.inverse_target_scale 类目常量一起删掉（键面 / 机制面 / 标签面三清）。不变量 = 源与产物
            // **双侧零残留** + 迁移器源码**零识别面**（防有人把键或分支写回来）。
            // 源码面（先剔注释再扫：注释里允许出现「为什么退役」的说明，代码面必须零识别）；
            string migrator = SourceLockKit.StripComments(
                File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "ForgeSkillMigrator.cs"), Utf8NoBom));
            Assert.DoesNotContain("inverse_target_scale", migrator);
            Assert.DoesNotContain("RemovedInverseTargetScale", migrator);
            string[] rows = { "W01_A02a", "W19_A02a" };
            for (int i = 0; i < rows.Length; i++)
            {
                Assert.False(Find(oldDefs, rows[i]).Member("delivery_params").Has("inverse_target_scale"),
                    "源库该键已随 R1b 退役，禁回添：" + rows[i]);
                Assert.False(Find(staged, rows[i]).Has("inverse_target_scale"), "反比缩放必须删除：" + rows[i]);
            }
            int leftover = 0;
            for (int i = 0; i < staged.Count; i++) if (staged[i].Has("inverse_target_scale")) leftover++;
            Assert.Equal(0, leftover);
        }

        [Fact]
        public void M10_W06A03a_DotValueFoldedToScale()
        {
            List<ForgeJsonValue> oldDefs;
            List<ForgeJsonValue> staged;
            ForgeMigrationReport report;
            Assert.True(TryRun(out oldDefs, out staged, out report));

            Assert.Equal(1, report.CountOf(ForgeMigrationCategories.FixW06A03aDotScale));
            List<ForgeJsonValue> blocks = Blocks(Find(staged, "W06_A03a"));
            Assert.Single(blocks);
            ForgeJsonValue prms = blocks[0].Member("params");
            Assert.Equal("apply_debuff", blocks[0].StringOr("kind", ""));
            Assert.Equal("dot", prms.StringOr("stat", ""));
            Assert.False(prms.Has("value"), "dot 块 value 键必须删（Q15 改读 scale）");
            Assert.Equal(0.5, prms.NumberOr("scale", -1));
            // 其余参数 verbatim（max_stacks / duration）；#23（2026-12-10 尘拍甲·删键）：
            // mark_blast_flat 死键已从源库删除 ⇒ 适配产物必缺席（本锁由「值=60」翻面为「键不存在」，防回添）。
            // legacy 退役批·R1b（§4.5 A11 同批）：`mark=w06_poison` 也已从源库删除（标记层账本/阈值引爆未配
            // 引爆伤害 ⇒ 无伤害损失，见规格 §4.5）⇒ 本锁第三次翻面为「mark 键不存在」，防回添。
            Assert.False(prms.Has("mark"), "§4.5 已退役 mark 键，禁回添");
            Assert.False(prms.Has("mark_blast_flat"), "#23 死键已删，禁回添");
            Assert.Equal(5, prms.NumberOr("max_stacks", -1));
            // 标准分批 b：duration 4 → 1（v3 value 被迁移器写死成 scale=0.5，只动 duration）
            Assert.Equal(1, prms.NumberOr("duration", -1));
        }

        // ---- helpers ----

        /// <summary>
        /// 旧行是否「引导行」（两条编码：legacy <c>delivery=channel_hold</c> wire，或 B2 起的「作者载体 +
        /// <c>delivery_params.channel_hold=1</c>」修饰键）。B5a 的万剑归宗两行走的是后者。
        /// </summary>
        private static bool IsChannelRow(ForgeJsonValue def)
        {
            if (string.Equals(def.StringOr("delivery", ""), "channel_hold", StringComparison.Ordinal)) return true;
            ForgeJsonValue dp = def.Member("delivery_params");
            if (dp == null || dp.Kind != ForgeJsonValue.ValueKind.Object) return false;
            string flag = dp.StringOr(SkillChannelCarrierRules.ChannelHoldParamKey, null);
            return flag != null && string.Equals(flag.Trim(), "1", StringComparison.Ordinal);
        }

        private static bool TryRun(out List<ForgeJsonValue> oldDefs, out List<ForgeJsonValue> staged, out ForgeMigrationReport report)
        {
            string stagedText;
            return TryRun(out oldDefs, out staged, out report, out stagedText);
        }

        private static bool TryRun(out List<ForgeJsonValue> oldDefs, out List<ForgeJsonValue> staged, out ForgeMigrationReport report, out string stagedText)
        {
            string path = Path.Combine(RepoRoot(), ForgeSkillMigrator.SourceRelativePath.Replace('/', Path.DirectorySeparatorChar));
            string source = Utf8NoBom.GetString(File.ReadAllBytes(path));

            int version;
            string error;
            Assert.True(ForgeSkillJson.TryParseLibrary(source, out oldDefs, out version, out error), error);
            Assert.Equal(1, version);

            Assert.True(ForgeSkillMigrator.TryMigrateLibrary(source, out stagedText, out report, out error), error);
            Assert.True(ForgeSkillJson.TryParseLibrary(stagedText, out staged, out version, out error), error);
            Assert.Equal(2, version);
            return true;
        }

        private static List<ForgeJsonValue> Blocks(ForgeJsonValue def)
        {
            ForgeJsonValue payloads = def.Member("payloads");
            return payloads == null ? new List<ForgeJsonValue>() : payloads.Items;
        }

        /// <summary>效果块参数的语义归一文本（剔除已登记删除的 dot.interval / apply_buff.refresh 两键）。</summary>
        private static string ParamsCanonical(ForgeJsonValue block)
        {
            ForgeJsonValue prms = block.Member("params");
            if (prms == null) return "";
            ForgeJsonValue copy = prms.Clone();
            copy.Remove("interval");
            copy.Remove("refresh");
            return copy.ToCanonicalText();
        }

        private static ForgeJsonValue Find(List<ForgeJsonValue> defs, string skillId)
        {
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].StringOr("skill_id", ""), skillId, StringComparison.Ordinal)) return defs[i];
            }
            throw new InvalidOperationException("找不到定义：" + skillId);
        }

        private static int CountZoneDurationZero(List<ForgeJsonValue> staged)
        {
            int count = 0;
            for (int i = 0; i < staged.Count; i++)
            {
                ForgeJsonValue dlv = staged[i].Member("delivery");
                if (dlv == null || !string.Equals(dlv.StringOr("kind", ""), "persistent_zone", StringComparison.Ordinal)) continue;
                if (dlv.Member("zone").NumberOr("duration", ForgeModelDefaults.ZoneDuration) == 0) count++;
            }
            return count;
        }

        /// <summary>造一条最小 V3 主动行（回退测试用）。</summary>
        private static void BuildLegacyActive(string skillId, string delivery, out ForgeJsonValue node)
        {
            node = ForgeJsonValue.NewObject();
            node.SetString("type", "active");
            node.SetString("skill_id", skillId);
            node.SetNumber("def_version", 1);
            node.SetString("name", skillId);
            node.SetString("targeting", "self");
            node.Set("target_params", ForgeJsonValue.NewObject());
            node.SetString("delivery", delivery);
            node.Set("delivery_params", ForgeJsonValue.NewObject());
            node.Set("payloads", ForgeJsonValue.NewArray());
            node.Set("empower", ForgeJsonValue.NewObject());
            node.SetBool("desc_auto", true);
        }

        /// <summary>造一条「开关型」最小 V3 主动行（instant + toggle enabled ⇒ 迁移为 zone，命中敏感类别）。</summary>
        private static void BuildLegacyToggleRow(string skillId, bool descAuto, out ForgeJsonValue node)
        {
            BuildLegacyActive(skillId, "instant", out node);
            node.SetBool("desc_auto", descAuto);
            var toggle = ForgeJsonValue.NewObject();
            toggle.SetBool("enabled", true);
            toggle.SetNumber("drain_per_sec", 2);
            toggle.SetString("drain_resource", "spirit");
            toggle.SetNumber("max_duration", 20);
            toggle.Set("off_payloads", ForgeJsonValue.NewArray());
            node.Set("toggle", toggle);
        }

        private static ForgeMigrationChange FindChange(ForgeMigrationReport report, string skillId)
        {
            for (int i = 0; i < report.Changes.Count; i++)
            {
                if (string.Equals(report.Changes[i].SkillId, skillId, StringComparison.Ordinal)) return report.Changes[i];
            }
            throw new InvalidOperationException("报告里找不到变更行：" + skillId);
        }

        /// <summary>取报告里某个 skill_id 所在的表格行（行首到行尾）。</summary>
        private static string RowOf(string markdown, string skillId)
        {
            string needle = "| `" + skillId + "` |";
            int start = markdown.IndexOf(needle, StringComparison.Ordinal);
            if (start < 0) throw new InvalidOperationException("报告里找不到行：" + skillId);
            int end = markdown.IndexOf('\n', start);
            return end < 0 ? markdown.Substring(start) : markdown.Substring(start, end - start);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
