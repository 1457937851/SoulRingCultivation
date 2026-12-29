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
    /// m10 龙母演出对齐波 片 2（真身 S04 冰霜龙母吐息接原版冰雾 + 原版音效）的回归锁。
    ///
    /// 锁五层：
    /// <list type="number">
    /// <item><b>常量锁</b>：三个原版资产名、口部锚点优先级、克隆侧剥离名单、存活秒数、包围盒兜底比例
    ///   全部是 Core 出厂常量（宿主层不得再抄一份字面量）。</item>
    /// <item><b>门控真值表</b>：<c>ShouldPlayBreath</c> 只认「施法者 soulId == S04 且预设 == cone」。
    ///   重点是 S08 冰霜巨人（借同一行 S04_A04、<c>plan.WuhunId</c> 也是 S04）必须为假——
    ///   这是本片唯一的高危误伤点。</item>
    /// <item><b>数据锁</b>：S04_A04 行确实是 <c>wuhun_id=S04</c> / <c>enemy_cone</c>，表现行预设确实是 <c>cone</c>
    ///   ——哪天有人改了这两处，本片演出会静默失效，必须在此先红。另加**负向数据锁**（三审 G1）：
    ///   S04 的 cone 行必须恰好是 {A01, A04}，槽1 借行 W10_A03 必须不是 cone——否则一次 7 发扇射
    ///   会叠 7 层冰雾。</item>
    /// <item><b>接线锁（源码锁）</b>：宿主层真的按 Core 判据门控（且用的是施法者 soulId，不是 plan.WuhunId）、
    ///   真的走「staging 剥离 → 定位 → 激活」四步顺序、程序化扇形零回归。源码锁一律先剔注释再匹配。</item>
    /// <item><b>单源锁</b>：水平朝向拍平（三审 S5）只在 <c>DdHorizontalAim</c> 一处实现，两个消费点都调它。</item>
    /// </list>
    /// 源码锁助手单源在 <c>tests/SourceLockKit.cs</c>（三审 S1：原来这里各有一份裸配平本地拷贝，
    /// 不识字符串/注释里的花括号，会静默假绿/假红）。
    /// </summary>
    public sealed class DragonBreathFxRulesTests
    {
        // ============================================================================================
        // ① 常量锁
        // ============================================================================================

        [Fact]
        public void DragonMotherSoulId_IsS04()
        {
            Assert.Equal("S04", DragonBreathFxRules.DragonMotherSoulId);
        }

        [Fact]
        public void BreathVfxPrefab_IsVanillaColdbreath()
        {
            // 注意：**不是** `fx_dragon_coldbreath`——那个名字不存在（`fx_` 前缀是猜的），
            // 本常量已按 valheim_Data/StreamingAssets/SoftRef/manifest_extended 现取核实存在。
            Assert.Equal("vfx_dragon_coldbreath", DragonBreathFxRules.BreathVfxPrefab);
        }

        [Fact]
        public void BreathSfxPrefabs_AreVanillaStartAndTrailon()
        {
            Assert.Equal("sfx_dragon_coldbreath_start", DragonBreathFxRules.BreathStartSfxPrefab);
            Assert.Equal("sfx_dragon_coldbreath_trailon", DragonBreathFxRules.BreathTrailSfxPrefab);
        }

        [Fact]
        public void MouthAnchorNames_AreExactlyJawEyePosHead_InPriorityOrder()
        {
            var names = DragonBreathFxRules.MouthAnchorNames;
            Assert.Equal(3, names.Count);
            Assert.Equal("Jaw", names[0]);       // 真口部优先
            Assert.Equal("EyePos", names[1]);    // 原版龙类吐息/视线标记
            Assert.Equal("Head", names[2]);      // 头骨兜底
        }

        [Fact]
        public void CloneStrippedComponents_AreExactlyTheFour()
        {
            // 三审 S6：名单已从「玩家侧」泛化到「克隆侧」（吐息 staging + 投射物造型整节点克隆都吃），
            // 名字随之 PlayerSide… → Clone…。
            var names = DragonBreathFxRules.CloneStrippedComponentNames;
            Assert.Equal(4, names.Count);
            Assert.Equal("ZNetView", names[0]);         // 联网：激活即建 ZDO（红线：零新 ZDO）
            Assert.Equal("ZSyncTransform", names[1]);   // 联网：从 ZDO 枪位置，非联网实例必炸
            Assert.Equal("TimedDestruction", names[2]); // 原版定时自毁，会与我们的存活秒数打架
            Assert.Equal("CamShaker", names[3]);        // 原版持续吐息音自带震屏（尘拍板：玩家侧不震屏）
        }

        [Fact]
        public void LifetimeConstants_AreTheAgreedSimplifiedTiming()
        {
            // 视觉：原版粒子寿命上限 15s + 1s 余量
            Assert.Equal(16f, DragonBreathFxRules.BreathVisualLifetimeSeconds, 3);
            // 起手音：与 SkillSounds.PlayPrefab 的 4s 同口径
            Assert.Equal(4f, DragonBreathFxRules.BreathStartSfxSeconds, 3);
            // 持续音：简化口径（不按原版 2.92s 包络，包络对齐属观感二段）
            Assert.Equal(2f, DragonBreathFxRules.BreathTrailSfxSeconds, 3);
            Assert.True(DragonBreathFxRules.BreathTrailSfxSeconds < DragonBreathFxRules.BreathVisualLifetimeSeconds,
                "持续音必须比冰雾短（音先收，雾再散）");
        }

        [Fact]
        public void FallbackMouthRatios_AreInsideUnitRange()
        {
            Assert.InRange(DragonBreathFxRules.FallbackMouthUpRatioOfHeight, 0.01f, 0.99f);
            Assert.InRange(DragonBreathFxRules.FallbackMouthForwardRatioOfHalfExtent, 0.01f, 0.99f);
        }

        [Fact]
        public void ConePresetWire_MatchesThePresentationSwitchBranch()
        {
            Assert.Equal("cone", DragonBreathFxRules.ConePresetWire);
        }

        // ============================================================================================
        // ② 门控真值表：施法者 soulId + 预设
        // ============================================================================================

        [Theory]
        [InlineData("S04", true)]
        [InlineData(" S04 ", true)]      // 首尾空白容忍（存档 id 被手工补空格时不至于静默失效）
        [InlineData("S08", false)]       // ★ 冰霜巨人借 S04_A04 行，必须不被误伤
        [InlineData("s04", false)]       // 不做大小写折叠：宁可不出冰雾，也绝不误判武魂
        [InlineData("S040", false)]      // 不做前缀匹配
        [InlineData("S4", false)]        // 不做宽松数值匹配
        [InlineData("", false)]
        [InlineData("   ", false)]
        [InlineData(null, false)]
        public void IsDragonMotherBreath_OnlyExactS04(string soulId, bool expected)
        {
            Assert.Equal(expected, DragonBreathFxRules.IsDragonMotherBreath(soulId));
        }

        [Theory]
        // 施法者是 S04 且预设 cone ⇒ 上原版吐息演出
        [InlineData("S04", "cone", true)]
        [InlineData("S04", "CONE", true)]
        [InlineData("S04", " cone ", true)]
        // 预设不是 cone ⇒ 不上（其它预设（nova/burst/beam…）零影响）
        [InlineData("S04", "nova", false)]
        [InlineData("S04", "beam", false)]
        [InlineData("S04", "", false)]
        [InlineData("S04", null, false)]
        // ★ 高危误伤点：S08 冰霜巨人借同一行 S04_A04（plan.WuhunId 恒 S04），预设同样是 cone
        [InlineData("S08", "cone", false)]
        // 空 / 未知 soulId
        [InlineData("", "cone", false)]
        [InlineData(null, "cone", false)]
        public void ShouldPlayBreath_RequiresS04CasterAndConePreset(string soulId, string preset, bool expected)
        {
            Assert.Equal(expected, DragonBreathFxRules.ShouldPlayBreath(soulId, preset));
        }

        [Fact]
        public void OtherS04Mechanics_PresetsNeverGateBreath()
        {
            // 三审 G1：门控触发面 = S04 的**全部 cone 预设技能**（现存 A01 龙息 + A04 冰龙吐息）。
            // 其余施放面（A02 nova / A03 shield / A05·A06 burst / A07 zone / A08 dash / A09 beam，
            // 以及 S04_volley 借行 W10_A03 的 burst、S04_obstacle 的障碍布局语义 wall）必须一律不上冰雾。
            foreach (string preset in new[] { "burst", "dash", "wall", "nova", "beam", "shield", "zone" })
            {
                Assert.False(DragonBreathFxRules.ShouldPlayBreath("S04", preset), preset + " 不该触发原版吐息");
            }
            Assert.True(DragonBreathFxRules.ShouldPlayBreath("S04", "cone"));
        }

        // ============================================================================================
        // ③ 剥离名单判据
        // ============================================================================================

        [Theory]
        [InlineData("ZNetView", true)]
        [InlineData("ZSyncTransform", true)]
        [InlineData("TimedDestruction", true)]
        [InlineData("CamShaker", true)]
        [InlineData(" ZNetView ", true)]
        // 名单外的组件一律不动（粒子系统 / 音效 / 点光 / 我们的驱动组件）
        [InlineData("ParticleSystem", false)]
        [InlineData("ZSFX", false)]
        [InlineData("Light", false)]
        [InlineData("LightFlicker", false)]
        [InlineData("DdTimedZNetDestroy", false)]
        [InlineData("znetview", false)]   // Ordinal 精确匹配：不给「以为剥了其实没剥」留缝
        [InlineData("", false)]
        [InlineData(null, false)]
        public void ShouldStripComponent_MatchesExactTypeNamesOnly(string typeName, bool expected)
        {
            Assert.Equal(expected, DragonBreathFxRules.ShouldStripComponent(typeName));
        }

        // ============================================================================================
        // ④ 数据锁：本片触发面的两个输入（行归属 + 预设）不能被人悄悄改掉
        // ============================================================================================

        [Fact]
        public void S04A04_RowIsWuhunS04_ConeTargeting_AndShapeRemappedPreset()
        {
            string[] active = ReadCsvRow("data", "active_skill_defs.csv", "S04_A04");
            Assert.Equal("S04", active[1]);        // wuhun_id —— 正是「按 plan.WuhunId 门控会误伤 S08」的根因
            Assert.Equal("enemy_cone", active[11]); // targeting

            string[] presentation = ReadCsvRow("data", "skill_presentation.csv", "S04_A04");
            // [规格同步 · 2026-12-22 预设按形状重配] 尘拍板全主动 vfx_preset 按 v4 实际形状重配：
            // v4 `S04_A04a` 的 targeting = enemy_circle_point ⇒ 本行 cone → nova。
            // 连带影响（已上报主模型档/尘）：原版冰雾触发面 `ShouldPlayBreath(soul, preset==cone)` 在 S04 不再命中
            // （S04 全部 9 个主动行重配后无 cone）——若需保留吐息演出，需另批改判据输入（如按技能行 id），本轮不擅改。
            Assert.Equal("nova", presentation[6]);
        }

        [Fact]
        public void ConePresetRowsOfS04_AreEmpty_AfterShapeRemap()
        {
            // 三审 G1 负向数据锁（原：S04 的 cone 行恰为 A01/A04）。
            // [规格同步 · 2026-12-22 预设按形状重配] 重配后 S04 无 enemy_cone/enemy_front_single 技能
            // （v4：A01 self→support、A04 enemy_circle_point→nova）⇒ S04 的 cone 行集合现为**空**。
            // 负向锁意图不变：若哪天 S04 冒出新 cone 行，一次施放多叠冰雾的风险仍会被本锁先红。
            var cone = new List<string>();
            int s04Rows = 0;
            foreach (string[] row in ReadCsv("data", "skill_presentation.csv"))
            {
                if (row.Length < 7) continue;
                string id = row[0];
                if (!id.StartsWith("S04_", StringComparison.Ordinal)) continue;
                s04Rows++;
                if (string.Equals(row[6], DragonBreathFxRules.ConePresetWire, StringComparison.OrdinalIgnoreCase)) cone.Add(id);
            }
            cone.Sort(StringComparer.Ordinal);
            Assert.Empty(cone);
            Assert.True(s04Rows >= 9, "S04 表现行数异常（预期 9 行，实际 " + s04Rows + "）");
        }

        [Fact]
        public void BorrowedVolleyRow_W10A03_IsNotCone_AndBorrowLinkIsSingleSource()
        {
            // S04 槽1 = S04_volley，真身借 W10_A03「冰锥」做 7 发扇射；该行预设必须是 non-cone。
            string[] presentation = ReadCsvRow("data", "skill_presentation.csv", "W10_A03");
            Assert.NotEqual(DragonBreathFxRules.ConePresetWire, presentation[6]);
            Assert.False(DragonBreathFxRules.ShouldPlayBreath("S04", presentation[6]));

            // 借行关系单源在 TrueBodyInputRules（改了 CSV 没改这里 = 断环；此处双向反锁）
            string input = StripComments(ReadSource("src", "Core", "TrueBodyInputRules.cs"));
            Assert.Contains("M(\"S04_volley\", \"冰晶弹幕\", \"W10_A03\")", input);
        }

        // ============================================================================================
        // ⑤ 接线锁：宿主层门控与生成链
        // ============================================================================================

        [Fact]
        public void PresentationGate_UsesCasterSoulId_NotPlanWuhunId_AndRunsBeforeProceduralCone()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "SoulSkillFx.cs")),
                "public static void SpawnPresentationVfx(");

            // 门控参数必须是施法者自己的 soulId（ctx.Soul），不是 plan.WuhunId
            Assert.Contains("string casterSoulId = ctx.Soul != null ? ctx.Soul.SoulId : \"\";", body);
            Assert.Contains("DragonBreathFxRules.ShouldPlayBreath(casterSoulId, preset)", body);
            Assert.DoesNotContain("ShouldPlayBreath(ctx.Plan.WuhunId", body);
            Assert.DoesNotContain("ShouldPlayBreath(wid", body);

            int gate = body.IndexOf("if (DragonBreathFxRules.ShouldPlayBreath(", StringComparison.Ordinal);
            int play = body.IndexOf("DdDragonBreathFx.Play(ctx.Caster, ctx.Forward);", StringComparison.Ordinal);
            int procedural = body.IndexOf("SpawnPresetVfx(ctx.Caster, preset", StringComparison.Ordinal);

            Assert.True(gate >= 0, "缺少 ShouldPlayBreath 门控");
            Assert.True(play > gate, "原版吐息演出必须在门控分支内被调用");
            Assert.True(procedural > play, "原版吐息演出必须在程序化预设之前起雾（一喷就有雾，不是雾后补）");
        }

        [Fact]
        public void ProceduralConeSweep_StillSpawned_VanillaBreathIsAdditive()
        {
            // 本片是**追加**原版冰雾，不撤程序化扇形（AoE 可读性零回归）。撤销时的改动必须落到测试上。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "SoulSkillFx.cs")),
                "public static void SpawnPresetVfx(");
            // [规格同步 · Stage E2] 24-case 收敛为形状映射表：cone 不再有独立 case，
            // 改为统一门口前置门控 + 形状表分流；程序化锥闪仍存在且旧类/旧 sparks 清零。
            Assert.Contains("if (p == \"cone\" && !PresentationVfxGateRules.ShouldDrawCone(presentationKey, targeting)) return;", body);
            Assert.Contains("PresentationPresetShapes.ShapeOf(p) ?? PresetShapeKind.Circle", body);
            Assert.Contains("SpawnPresetConeFlash(origin, fwd, radius, angle, s, color);", body);
            Assert.DoesNotContain("DdConeSweepVfx.Spawn(", body);
            Assert.DoesNotContain("vfx_HitSparks", body);
        }

        [Fact]
        public void SpawnStaged_DoesStripBeforePositionsAndActivates_ThenSchedulesDestroy()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "SoulSkillFx.cs")),
                "private static void SpawnStaged(");

            // 四步顺序：非激活 staging → 剥离 → 定位 → 脱离 staging（激活）
            int stagingInactive = body.IndexOf("staging.SetActive(false);", StringComparison.Ordinal);
            int instantiate = body.IndexOf("UnityEngine.Object.Instantiate(prefab, staging.transform)", StringComparison.Ordinal);
            int strip = body.IndexOf("StripPlayerSideComponents(go);", StringComparison.Ordinal);
            int position = body.IndexOf("go.transform.position = pos;", StringComparison.Ordinal);
            int rotation = body.IndexOf("go.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);", StringComparison.Ordinal);
            int activate = body.IndexOf("go.transform.SetParent(null, true);", StringComparison.Ordinal);
            int destroy = body.IndexOf("ZNetDestroyUtil.ScheduleDestroy(go, lifetimeSeconds);", StringComparison.Ordinal);
            int stagingCleanup = body.IndexOf("UnityEngine.Object.Destroy(staging);", StringComparison.Ordinal);

            Assert.True(stagingInactive >= 0, "缺少非激活 staging（不挂起 Awake 就剥离不了）");
            Assert.True(instantiate > stagingInactive, "实例化必须在 staging 已非激活之后");
            Assert.True(strip > instantiate, "剥离必须在实例化之后");
            Assert.True(position > strip, "定位必须在剥离之后（剥离期间 staging 还非激活）");
            Assert.True(rotation > position, "朝向在定位之后设置");
            Assert.True(activate > rotation, "激活（脱离 staging）必须在定位/定向之后——World 空间粒子以那一刻的坐标为发射原点");
            Assert.True(destroy > activate, "存活秒数在激活之后才排程");
            Assert.True(stagingCleanup > destroy, "staging 容器必须在 finally 里销毁（且晚于排程，子物件已脱离）");
        }

        [Fact]
        public void StripConsumer_OnlyConsultsCoreList_AndDestroyImmediate()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "SoulSkillFx.cs")),
                "private static void StripPlayerSideComponents(");
            // 判据来自 Core 单源，宿主不许自己列类型名（含 CamShaker 字面量）
            Assert.Contains("DragonBreathFxRules.ShouldStripComponent(c.GetType().Name)", body);
            Assert.Contains("UnityEngine.Object.DestroyImmediate(c);", body);
            Assert.DoesNotContain("CamShaker", body);
            Assert.DoesNotContain("ZNetView", body);
        }

        [Fact]
        public void DragonBreathHost_HasNoVanillaAssetNameLiterals()
        {
            // 资产名单源在 Core：宿主层出现字面量就是「两处各写」，改一处必漏一处
            string soulFx = StripComments(ReadSource("src", "SoulSkillFx.cs"));
            Assert.DoesNotContain("\"vfx_dragon_coldbreath\"", soulFx);
            Assert.DoesNotContain("\"sfx_dragon_coldbreath_start\"", soulFx);
            Assert.DoesNotContain("\"sfx_dragon_coldbreath_trailon\"", soulFx);

            string morph = StripComments(ReadSource("src", "BeastMorph.cs"));
            Assert.DoesNotContain("dragon_coldbreath", morph);
        }

        [Fact]
        public void MouthAnchor_UsesCloneRegistry_AnchorFirst_BoundsFallbackLast()
        {
            string morph = StripComments(ReadSource("src", "BeastMorph.cs"));
            string body = ExtractMethodBody(morph, "public static bool TryGetTrueFormMouthPoint(");

            // 没有活跃克隆体 ⇒ false（调用方据此保持旧观感，绝不凭空喷雾）
            Assert.Contains("s_trueForms.TryGetValue(p.GetInstanceID(), out clone)", body);
            Assert.Contains("return false;", body);

            int anchor = body.IndexOf("FindMouthAnchor(clone.transform)", StringComparison.Ordinal);
            int fallback = body.IndexOf("TryFallbackMouthPoint(clone", StringComparison.Ordinal);
            Assert.True(anchor >= 0, "缺少名字锚点（Jaw/EyePos/Head）解析");
            Assert.True(fallback > anchor, "包围盒兜底必须排在名字锚点之后");

            // 锚点查找：外层先循环候选名（优先级），内层才遍历子树
            string find = ExtractMethodBody(morph, "private static Transform FindMouthAnchor(");
            int nameLoop = find.IndexOf("for (int n = 0; n < names.Count; n++)", StringComparison.Ordinal);
            int treeLoop = find.IndexOf("for (int i = 0; i < all.Length; i++)", StringComparison.Ordinal);
            Assert.True(nameLoop >= 0 && treeLoop > nameLoop, "名字优先级循环必须在子树遍历之外（否则 Head 会抢走 Jaw）");
            Assert.Contains("DragonBreathFxRules.MouthAnchorNames", find);
            Assert.Contains("StringComparison.OrdinalIgnoreCase", find);

            // 兜底比例同样来自 Core 单源
            string fallbackBody = ExtractMethodBody(morph, "private static bool TryFallbackMouthPoint(");
            Assert.Contains("DragonBreathFxRules.FallbackMouthUpRatioOfHeight", fallbackBody);
            Assert.Contains("DragonBreathFxRules.FallbackMouthForwardRatioOfHalfExtent", fallbackBody);
        }

        [Fact]
        public void MouthPointFalseMeansNoCloneOrNoBounds_NeverAPhantomMouth()
        {
            // 三审 S3：false 的语义是两种「量不到嘴」——① 没有活跃克隆体（含 p == null）；
            // ② 有克隆体但名字锚点全落空且量不出渲染包围盒。两种都必须是「演出整体不说话」。
            string morph = StripComments(ReadSource("src", "BeastMorph.cs"));
            string body = ExtractMethodBody(morph, "public static bool TryGetTrueFormMouthPoint(");
            string fallback = ExtractMethodBody(morph, "private static bool TryFallbackMouthPoint(");

            Assert.Contains("if (p == null) return false;", body);
            Assert.Contains("return TryFallbackMouthPoint(clone, p.transform.forward, out point);", body);
            // 兜底入口先量包围盒：量不到就 false（不编造坐标）
            Assert.Contains("if (!TryRendererBounds(clone, out b)) return false;", fallback);
            // 只读：方法体内不得写世界（不建物件、不改变换）
            Assert.DoesNotContain("SetParent(", body);
            Assert.DoesNotContain("Instantiate(", body);
            Assert.DoesNotContain(".position =", body);
        }

        // ============================================================================================
        // ⑥ 单源锁（三审 S5）：水平朝向拍平只有一处实现，两个消费点都调它
        // ============================================================================================

        [Fact]
        public void HorizontalAim_IsSingleSource_AndBothConsumersCallIt()
        {
            string soulFx = StripComments(ReadSource("src", "SoulSkillFx.cs"));
            Assert.Contains("internal static class DdHorizontalAim", soulFx);
            Assert.Contains("DdHorizontalAim.Flatten(forward, caster.transform.forward)", soulFx);
            // 旧的内联副本（吐息侧）必须彻底消失，否则就是「同语义两处各写」
            Assert.DoesNotContain("Vector3 cf = caster.transform.forward;", soulFx);

            string morph = StripComments(ReadSource("src", "BeastMorph.cs"));
            Assert.Contains("DdHorizontalAim.Flatten(forward, clone.transform.forward)", morph);
            Assert.DoesNotContain("Vector3 cf = clone.transform.forward;", morph);

            // 助手本体四步顺序：拍平 → 退化回落 → +Z → 归一（与旧内联实现逐位一致）
            string helper = ExtractMethodBody(soulFx, "public static Vector3 Flatten(");
            int flatten = helper.IndexOf("new Vector3(forward.x, 0f, forward.z)", StringComparison.Ordinal);
            int fallback = helper.IndexOf("new Vector3(fallbackForward.x, 0f, fallbackForward.z)", StringComparison.Ordinal);
            int z = helper.IndexOf("fwd = Vector3.forward;", StringComparison.Ordinal);
            int norm = helper.IndexOf("fwd.Normalize();", StringComparison.Ordinal);
            Assert.True(flatten >= 0 && fallback > flatten && z > fallback && norm > z,
                "拍平 → 退化回落 → +Z → 归一 四步顺序必须保持");
            // 阈值常量与旧内联实现同为 1e-4f（插件层类型，测试工程不引 Unity，故按源码锁）
            Assert.Contains("public const float MinSqrMagnitude = 1e-4f;", soulFx);
        }

        // ============================================================================================
        // 辅助（仓内既有范式：SkillMarkedPointTeleportTests / AdminPanelWiringLockTests）
        // ============================================================================================

        private static string[] ReadCsvRow(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length - 1; i++) path = Path.Combine(path, parts[i]);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
            string[] lines = text.Split('\n');
            string id = parts[parts.Length - 1];
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith(id + "|", StringComparison.Ordinal)) return line.Split('|');
            }
            Assert.Fail("在 " + path + " 里找不到行：" + id);
            return null;
        }

        /// <summary>整表按行切开（`|` 分隔；表头行原样保留，由调用方按前缀过滤）。</summary>
        private static List<string[]> ReadCsv(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
            string[] lines = text.Split('\n');
            var rows = new List<string[]>();
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                rows.Add(line.Split('|'));
            }
            return rows;
        }

        /// <summary>
        /// 三审 S1：本地签名保留（调用点零改动），实现委托单源 <see cref="SourceLockKit"/>——
        /// 旧本地拷贝按裸花括号配平，方法体里一旦出现 <c>"}"</c> 或 <c>// {</c> 就会提前截断/错配（静默假绿）。
        /// </summary>
        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        /// <summary>
        /// 三审 S1：同上，剔注释委托单源（<see cref="SourceLockKit.StripComments"/> 认 verbatim / 插值字符串；
        /// 旧本地拷贝会把 <c>"a//b"</c> 的尾巴当注释吃掉，也可能把字符串里的 <c>/*</c> 当块注释入口）。
        /// </summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
