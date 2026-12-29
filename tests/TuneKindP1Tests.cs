using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 精调 P1（2026-12-07 尘拍板：位移技能与治疗技能也能吃精调）：
    /// <list type="number">
    /// <item>分类口径 —— <see cref="TuneInvestmentRules.ClassifyForTune(SkillDefV3)" /> 四类 + 判定顺序（真实 skill_id）；</item>
    /// <item>位移 —— 效果段放大距离（投 60 ⇒ ×1.30），6 米地板作用于**缩放后**；</item>
    /// <item>治疗 —— 效果段放大治疗量（投 60 ⇒ ×1.30），溢出转护盾吃缩放后的量；</item>
    /// <item>未投入 —— 位移/治疗两条链逐位基线（不引入舍入）；</item>
    /// <item>宿主接线 —— TraversalRuntime / SkillPayloadExecutor / TunePanel / dd_tune 的源码锁。</item>
    /// </list>
    /// <para>手算对照（报告同步登记）：
    /// 投 60 ⇒ 倍率 1 + 0.005×60 = 1.30；
    /// 位移 12 米（环系数 1.0）⇒ 15.6 米；20 米 × 环 0.2（= 4）再 ×1.30 = 5.2 ⇒ 被 6 米地板兜成 6；
    /// 30 米 × 环 0.2（= 6）再 ×1.30 = 7.8 ⇒ 越过地板取 7.8；
    /// 治疗 45 ⇒ 58.5；120 ⇒ 156；满血 90/100 时回 58.5 ⇒ 溢出 48.5 转盾。</para>
    /// </summary>
    public sealed class TuneKindP1Tests
    {
        private const float Eps = 1e-4f;

        // ============================================================================================
        // 一、分类口径（四类 + 顺序）
        // ============================================================================================

        /// <summary>
        /// 四类各 ≥2 例，全部用**内置库真实 skill_id**（不是手搓 def）：分类必须与随包数据一致。
        /// 三条顺序陷阱专门各占一行：
        ///   · W04_A01a = dash_move + damage ⇒ 仍算**位移**（规则①先于③）；
        ///   · W05_A03a = heal_resource + damage ⇒ 算**伤害**（规则③压过②，防同一条效果段双倍放大）；
        ///   · W01_A01a = empower + attack_payload=launch_projectile ⇒ 算**伤害**（嵌套载荷必须计入）。
        /// </summary>
        [Theory]
        [InlineData("W01_A04a", TuneSkillKind.Displacement)]   // dash_move + apply_buff（纯位移附赠状态）
        [InlineData("W02_A04a", TuneSkillKind.Displacement)]
        [InlineData("W04_A01a", TuneSkillKind.Displacement)]   // 顺序①：位移 + 伤害仍算位移
        [InlineData("W05_A07a", TuneSkillKind.Heal)]           // instant：护盾 + 回血 120
        [InlineData("W10_A07a", TuneSkillKind.Heal)]           // instant：回血 45（面板样例数）
        [InlineData("W03_A09a", TuneSkillKind.Heal)]           // empower 嵌套 heal_resource（回魂力 3）
        [InlineData("W01_A01a", TuneSkillKind.Damage)]         // empower 嵌套 launch_projectile
        [InlineData("W01_A02a", TuneSkillKind.Damage)]         // channel_hold：主载荷 damage
        [InlineData("W05_A03a", TuneSkillKind.Damage)]         // 顺序③：治疗 + 伤害 ⇒ 伤害
        [InlineData("W02_A03a", TuneSkillKind.Unsupported)]    // empower + apply_debuff（无伤害无治疗）
        [InlineData("W01_A07a", TuneSkillKind.Unsupported)]    // instant：纯 apply_buff
        public void ClassifyForTune_RealSkills_FourKinds(string skillId, TuneSkillKind expected)
        {
            SkillDefV3 def = BaselineDef(skillId);
            Assert.NotNull(def);
            Assert.Equal(expected, TuneInvestmentRules.ClassifyForTune(def));
        }

        /// <summary>
        /// 面板/dd_tune/治疗闸走的是**计划版**分类（LearnedSkill 侧拿不到 def），它必须与 def 版逐条同结论
        /// ——否则「面板显示伤害、运行时按治疗放大」这类分叉无人能查。
        /// </summary>
        [Theory]
        [InlineData("W01_A04a", TuneSkillKind.Displacement)]
        [InlineData("W04_A01a", TuneSkillKind.Displacement)]
        [InlineData("W05_A07a", TuneSkillKind.Heal)]
        [InlineData("W10_A07a", TuneSkillKind.Heal)]
        [InlineData("W03_A09a", TuneSkillKind.Heal)]
        [InlineData("W01_A01a", TuneSkillKind.Damage)]
        [InlineData("W01_A02a", TuneSkillKind.Damage)]
        [InlineData("W05_A03a", TuneSkillKind.Damage)]
        [InlineData("W02_A03a", TuneSkillKind.Unsupported)]
        [InlineData("W01_A07a", TuneSkillKind.Unsupported)]
        public void ClassifyForTune_PlanPath_MatchesDefPath(string skillId, TuneSkillKind expected)
        {
            SkillDefV3 def = BaselineDef(skillId);
            Assert.NotNull(def);

            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), "编译失败 " + skillId + "：" + error);
            Assert.NotNull(plan);

            Assert.Equal(expected, TuneInvestmentRules.ClassifyForTune(plan));
            // 两条路必须同结论（def 版是工单口径，plan 版是运行口径）
            Assert.Equal(TuneInvestmentRules.ClassifyForTune(def), TuneInvestmentRules.ClassifyForTune(plan));
            // TuneInvestmentRuntime.TuneSkillOf 的回落前提：计划必须带主定义 id（赋能旁表计划同一条降型链）
            Assert.Equal(skillId, plan.SkillId);
        }

        /// <summary>
        /// 整库分布锁（数据形状）：515 条内置定义按本口径落到 伤害 229 / 位移 17 / 治疗 12 / 未支持 257。
        /// 为什么写死：分类规则若被改顺序或漏掉 empower 嵌套载荷，这四个数会立刻变（比逐条抽检灵敏得多）。
        /// 【翻牌约定】后续波次增删内置定义时同步改这里的四个数（与 SkillBaselineFileTests 的 515 条同款）。
        /// </summary>
        [Fact]
        public void ClassifyForTune_BaselineDistribution()
        {
            List<SkillDefV3> defs = new List<SkillDefV3>(BaselineDefs());
            Assert.Equal(1562, defs.Count);

            int damage = 0, displacement = 0, heal = 0, unsupported = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                switch (TuneInvestmentRules.ClassifyForTune(defs[i]))
                {
                    case TuneSkillKind.Damage: damage++; break;
                    case TuneSkillKind.Displacement: displacement++; break;
                    case TuneSkillKind.Heal: heal++; break;
                    default: unsupported++; break;
                }
            }

            // 【S 系落库波 2026-12-07】1010 → **1082**（+72 条 S 系 Boss 主动技，兽模板九槽）：
            // 其中 40 条有伤害（#1/#2/#4/#7/#8 × 8 Boss）⇒ 伤害 229 → **269**；其余 32 条是纯 buff
            // （#3/#5/#6/#9）⇒ 主动未支持 248 → **280**；位移 17 / 治疗 12 一位未动（S 系无位移、无 heal_resource）。
            // 【小机制片 A 2026-12-08：伤害 269 → 268，主动未支持 280 → 281，未支持总数 784 → 785。
            //   位移 = `W08_A02a` 连弩：由 `empower` + `empower.attack_payload:damage`（占位近似）改成
            //   `instant` + `apply_buff:attack_interval_pct`（真间隔豁免）。伤害位 −1（它的伤害只躺在 empower
            //   旁表里，本分类会扫旁表），主动未支持 +1（纯 buff 无伤害/无位移/无治疗）⇒ 未支持总数随动。】
            // 【P2 小机制片 B 2026-12-08】W08_A07a 瞄准摘掉占位附伤载荷、改纯追踪通道 ⇒
            // 伤害再 −1，主动未支持再 +1（Empower 投送 + 零载荷 = Unsupported，
            // 见 Classify 顺序：位移 > 治疗 > 伤害 > 未支持）；位移/治疗一位未动。
            // 【合并 2026-12-08：A+B 两片叠加 ⇒ 伤害 269 → **267**，未支持总数 784 → **786**。】
            // 可精调面（主动技）里「未支持」= 282 条（A+B 两片各 +1）：面板必须对这些行不渲染效果段（UI 锁另测）。
            // 【元素转换片 2026-12-08（P0-3）：伤害 269 → **255**，未支持 784 → **798**，主动未支持 280 → **294**】
            // 唯一位移 = 14 条元素技（W04_A09b/d、W05_A09b/d、W01_A10a/b、W02_A09a/b、W02_A10a/b、W03_A10a/b、
            // W03_A11a/b）从 `delivery=empower + attack_payload:damage` 改成 `instant + apply_buff`（转换百分比）——
            // 分类器按「有没有伤害块/赋能伤害载荷」判 Damage，那 14 条不再有任何伤害块 ⇒ 落 Unsupported（面板不渲染效果段）。
            // 4 条开关变法本来就无伤害块 ⇒ 无关。位移 17 / 治疗 12 不动。
            // 可精调面（主动技）里「未支持」= 294 条：面板必须对这些行不渲染效果段（UI 锁另测）。
            // 【合并 2026-12-08：A(−1/+1) + B(−1/+1) + 元素转换(−14/+14) 叠加 ⇒ 伤害 269 → **253**，未支持 784 → **800**。】
            // 【片 4a-1R 2026-12-09：伤害 253 → **254**，未支持 800 → **799**，主动未支持 296 → **295**。
            //   唯一位移 = W05_A02a：处决 marker 块在计划里是一块普通 damage 载荷（适配器出料 scale 钉 1 中性），
            //   TuneInvestmentRules.ClassifyForTune 按 kind 判 Damage ⇒ 该行从「未支持」进 Damage（面板将渲染
            //   伤害段，scale=1）。规格 §15 B7 明确保留该块；显示面收口归 4b（desc/调优链对齐批）。】
            // 【片 B6-a 2026-12-09：伤害 254 → **256**，未支持 799 → **797**，主动未支持 295 → **293**。
            //   唯一位移 = W01_A06a / W19_A06a：固定 120 反击折算成 `damage{scale:1,type:slash}`（尘拍随强度缩放）
            //   ⇒ 两行从「未支持」进 Damage（面板将渲染伤害段）。位移 17 / 治疗 12 不动。】
            Assert.Equal(256, damage);
            Assert.Equal(17, displacement);
            Assert.Equal(12, heal);
            Assert.Equal(1277, unsupported);
            Assert.Equal(1562, damage + displacement + heal + unsupported);
            // 增量 = 504 条被动 + 32 条 S 系纯 buff + 1 条小机制纯 buff + 14 条元素转换技
            // （552 → 551：片 4a-1R 后 W05_A02a 退出「未支持」，小机制纯 buff 由 2 → 1；
            //  551 → 549：片 B6-a 后 W01/W19 两条退出「未支持」）
            Assert.Equal(1029, unsupported - 248);

            // 可精调面（主动技）里「未支持」= 296 条（280 + A1 + B1 + 元素转换14）：面板必须对这些行不渲染效果段（UI 锁另测）。
            int activeUnsupported = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i].Kind != SkillDefKind.Active) continue;
                if (TuneInvestmentRules.ClassifyForTune(defs[i]) == TuneSkillKind.Unsupported) activeUnsupported++;
            }
            Assert.Equal(293, activeUnsupported);   // 295 → 293（片 B6-a：W01_A06a/W19_A06a 进 Damage）
        }

        /// <summary>
        /// 顺序的**唯一实现**直测（不依赖数据）：位移最优先，其次「治疗且无伤害」，再次伤害，最后未支持。
        /// 六种入参组合覆盖全部优先级关系。
        /// </summary>
        [Fact]
        public void Classify_OrderingIsDisplacementThenHealThenDamage()
        {
            // 位移压过一切（含治疗/伤害同时存在）
            Assert.Equal(TuneSkillKind.Displacement,
                TuneInvestmentRules.Classify(SkillDelivery.DashMove, false, false));
            Assert.Equal(TuneSkillKind.Displacement,
                TuneInvestmentRules.Classify(SkillDelivery.DashMove, true, true));
            // 治疗只在「无伤害」时成立
            Assert.Equal(TuneSkillKind.Heal, TuneInvestmentRules.Classify(SkillDelivery.Instant, true, false));
            Assert.Equal(TuneSkillKind.Damage, TuneInvestmentRules.Classify(SkillDelivery.Instant, true, true));
            // 伤害
            Assert.Equal(TuneSkillKind.Damage, TuneInvestmentRules.Classify(SkillDelivery.Instant, false, true));
            // 其余
            Assert.Equal(TuneSkillKind.Unsupported, TuneInvestmentRules.Classify(SkillDelivery.Instant, false, false));
            Assert.Equal(TuneSkillKind.Unsupported, TuneInvestmentRules.Classify(SkillDelivery.Empower, false, false));
        }

        /// <summary>null / 空载荷的定义一律「未支持」（不认识就别放大效果段）。</summary>
        [Fact]
        public void ClassifyForTune_NullOrEmpty_IsUnsupported()
        {
            Assert.Equal(TuneSkillKind.Unsupported, TuneInvestmentRules.ClassifyForTune((SkillDefV3)null));
            Assert.Equal(TuneSkillKind.Unsupported, TuneInvestmentRules.ClassifyForTune((SkillPrimitivePlan)null));

            var empty = new SkillDefV3 { SkillId = "CUST_EMPTY", Delivery = SkillDelivery.Instant };
            Assert.Equal(TuneSkillKind.Unsupported, TuneInvestmentRules.ClassifyForTune(empty));

            // 载荷种类判定同为单源
            Assert.True(TuneInvestmentRules.IsDamageFamilyPayload(SkillPayloadKind.Damage));
            Assert.True(TuneInvestmentRules.IsDamageFamilyPayload(SkillPayloadKind.Dot));
            Assert.True(TuneInvestmentRules.IsDamageFamilyPayload(SkillPayloadKind.LaunchProjectile));
            Assert.False(TuneInvestmentRules.IsDamageFamilyPayload(SkillPayloadKind.HealResource));
            Assert.False(TuneInvestmentRules.IsDamageFamilyPayload(SkillPayloadKind.ApplyBuff));
            Assert.True(TuneInvestmentRules.IsHealPayload(SkillPayloadKind.HealResource));
            Assert.False(TuneInvestmentRules.IsHealPayload(SkillPayloadKind.Damage));
        }

        /// <summary>四类显示名 + 段名 + 是否有可调效果段（词表单源：面板/命令都只打印这三个函数）。</summary>
        [Fact]
        public void KindLabelsAndSegmentLabels_AreSingleSource()
        {
            Assert.Equal("伤害", TuneInvestmentRules.KindLabel(TuneSkillKind.Damage));
            Assert.Equal("位移", TuneInvestmentRules.KindLabel(TuneSkillKind.Displacement));
            Assert.Equal("治疗", TuneInvestmentRules.KindLabel(TuneSkillKind.Heal));
            Assert.Equal("未支持", TuneInvestmentRules.KindLabel(TuneSkillKind.Unsupported));

            Assert.Equal("伤害", TuneInvestmentRules.EffectSegmentLabel(TuneSkillKind.Damage));
            Assert.Equal("距离", TuneInvestmentRules.EffectSegmentLabel(TuneSkillKind.Displacement));
            Assert.Equal("治疗量", TuneInvestmentRules.EffectSegmentLabel(TuneSkillKind.Heal));
            Assert.Equal("", TuneInvestmentRules.EffectSegmentLabel(TuneSkillKind.Unsupported));

            Assert.True(TuneInvestmentRules.HasEffectSegment(TuneSkillKind.Damage));
            Assert.True(TuneInvestmentRules.HasEffectSegment(TuneSkillKind.Displacement));
            Assert.True(TuneInvestmentRules.HasEffectSegment(TuneSkillKind.Heal));
            Assert.False(TuneInvestmentRules.HasEffectSegment(TuneSkillKind.Unsupported));

            // 百分比增量文本（面板位移/治疗行的「+30%」）单源
            Assert.Equal("+30%", TuneInvestmentRules.PercentDeltaText(TuneInvestmentRules.DamageMultiplier(60)));
            Assert.Equal("+0.5%", TuneInvestmentRules.PercentDeltaText(TuneInvestmentRules.DamageMultiplier(1)));
            Assert.Equal("+0%", TuneInvestmentRules.PercentDeltaText(1f));
            Assert.Equal("—", TuneInvestmentRules.PercentDeltaText(float.NaN));
        }

        // ============================================================================================
        // 二、位移：效果段 ⇒ 距离（投 60 ⇒ ×1.30；6 米地板作用于缩放后）
        // ============================================================================================

        /// <summary>投 60 点 ⇒ 倍率 1.30（面板与运行时的乘区同一条 Core 函数）。</summary>
        [Fact]
        public void DashTune_SixtyPoints_IsOnePointThree()
        {
            float tune = TuneInvestmentRules.DamageMultiplier(60);
            Assert.Equal(1.3f, tune, 4);

            // 12 米、环 9（系数 1.0）⇒ 15.6 米（= 面板样例「基础 12 米 → 15.6 米」）
            Assert.Equal(15.6f, TraversalRules.ScaleDashDistance(12f, 1f, tune), 3);
            // 精调前仍是 12 米（before 那一半没被改）
            Assert.Equal(12f, TraversalRules.ScaleDashDistance(12f, 1f), 4);
        }

        /// <summary>
        /// 地板**作用于缩放后**（环系数 × 精调都乘完再与地板比）：
        /// 低环低投入被兜到 6 米，低环**高投入**能把距离推过地板。
        /// </summary>
        [Fact]
        public void DashTune_FloorAppliesAfterScaling()
        {
            float tune = TuneInvestmentRules.DamageMultiplier(60);   // 1.30
            const float lowRing = 0.2f;                              // 十年档环系数下限

            // 20 × 0.2 = 4 ⇒ 地板 6；再 ×1.30 = 5.2 仍 < 6 ⇒ 仍 6（精调不能突破地板下界）
            Assert.Equal(6f, TraversalRules.ScaleDashDistance(20f, lowRing), 4);
            Assert.Equal(6f, TraversalRules.ScaleDashDistance(20f, lowRing, tune), 4);

            // 30 × 0.2 = 6（恰好地板）；再 ×1.30 = 7.8 ⇒ 越过地板取 7.8（高投入才看得见的收益）
            Assert.Equal(6f, TraversalRules.ScaleDashDistance(30f, lowRing), 4);
            Assert.Equal(7.8f, TraversalRules.ScaleDashDistance(30f, lowRing, tune), 3);

            // 地板不得超过作者声明的基距离：base 5 ⇒ 地板 5；5 ×0.2×1.30 = 1.3 ⇒ 5
            Assert.Equal(5f, TraversalRules.ScaleDashDistance(5f, lowRing, tune), 4);

            // 高环 + 高投入 = 纯倍数（12 × 1.0 × 1.30 = 15.6）
            Assert.Equal(15.6f, TraversalRules.ScaleDashDistance(12f, 1f, tune), 3);
        }

        /// <summary>
        /// 未投入 ⇒ **逐位基线**：三参版与两参版比特级相等（乘 1f 不引入舍入）；
        /// 异常倍率（NaN / ≤0）按 1 处理，绝不把距离乘成 0 或 NaN。
        /// </summary>
        [Fact]
        public void DashTune_NoInvestment_IsBitIdentical()
        {
            float[] bases = { 5f, 6f, 12f, 20f, 30f, 40f };
            float[] rings = { 0.2f, 0.31427f, 0.75413f, 1f };
            for (int i = 0; i < bases.Length; i++)
            {
                for (int r = 0; r < rings.Length; r++)
                {
                    float legacy = TraversalRules.ScaleDashDistance(bases[i], rings[r]);
                    float tuned = TraversalRules.ScaleDashDistance(bases[i], rings[r], 1f);
                    Assert.True(BitConverter.SingleToInt32Bits(legacy) == BitConverter.SingleToInt32Bits(tuned),
                        "未投入必须逐位相同：base=" + bases[i] + " ring=" + rings[r]);
                    // 异常倍率同样回落到未投入口径
                    Assert.True(BitConverter.SingleToInt32Bits(legacy)
                        == BitConverter.SingleToInt32Bits(TraversalRules.ScaleDashDistance(bases[i], rings[r], float.NaN)));
                    Assert.True(BitConverter.SingleToInt32Bits(legacy)
                        == BitConverter.SingleToInt32Bits(TraversalRules.ScaleDashDistance(bases[i], rings[r], 0f)));
                    Assert.True(BitConverter.SingleToInt32Bits(legacy)
                        == BitConverter.SingleToInt32Bits(TraversalRules.ScaleDashDistance(bases[i], rings[r], -2f)));
                }
            }
        }

        // ============================================================================================
        // 三、治疗：效果段 ⇒ 治疗量（投 60 ⇒ ×1.30；溢出转护盾吃缩放后的量）
        // ============================================================================================

        /// <summary>投 60 点 ⇒ 治疗量 ×1.30（45 ⇒ 58.5、120 ⇒ 156）。</summary>
        [Fact]
        public void HealTune_SixtyPoints_ScalesAmount()
        {
            Assert.Equal(58.5f, TuneInvestmentRules.ScaleEffectAmount(45f, 60), 3);
            Assert.Equal(156f, TuneInvestmentRules.ScaleEffectAmount(120f, 60), 4);
        }

        /// <summary>未投入 ⇒ 逐位基线（含 0/负投入与 NaN 透传：不乘就不该动值）。</summary>
        [Fact]
        public void HealTune_NoInvestment_IsBitIdentical()
        {
            float[] values = { 3f, 4f, 20f, 25f, 45f, 120f, 0f, -7f };
            for (int i = 0; i < values.Length; i++)
            {
                Assert.True(BitConverter.SingleToInt32Bits(values[i])
                    == BitConverter.SingleToInt32Bits(TuneInvestmentRules.ScaleEffectAmount(values[i], 0)));
                Assert.True(BitConverter.SingleToInt32Bits(values[i])
                    == BitConverter.SingleToInt32Bits(TuneInvestmentRules.ScaleEffectAmount(values[i], -30)));
            }
            Assert.True(float.IsNaN(TuneInvestmentRules.ScaleEffectAmount(float.NaN, 0)));
        }

        /// <summary>计划侧基础回复量只算 amount 分量：W10_A07a = 45、W05_A07a = 120（护盾那个 apply_buff 不计）；
        /// 纯 ratio 型（W13_A07a 回复比例 = 1）取不到绝对基础值 ⇒ 0（面板只显示百分比）。</summary>
        [Fact]
        public void BaseHealAmount_ReadsMainHealPayloadsOnly()
        {
            // [规格同步 · 2026-12-25 组合拳批] W10_A07a heal amount 45→90
            Assert.Equal(90f, TuneInvestmentRules.BaseHealAmount(PlanOf("W10_A07a")), 4);
            Assert.Equal(120f, TuneInvestmentRules.BaseHealAmount(PlanOf("W05_A07a")), 4);
            Assert.Equal(0f, TuneInvestmentRules.BaseHealAmount(PlanOf("W13_A07a")), 4);
            // 非治疗技能没有回复量
            Assert.Equal(0f, TuneInvestmentRules.BaseHealAmount(PlanOf("W01_A01a")), 4);
            Assert.Equal(0f, TuneInvestmentRules.BaseHealAmount(null), 4);
        }

        // ============================================================================================
        // 四、宿主接线源码锁（运行时不吃不到时，上面的算术全白测）
        // ============================================================================================

        /// <summary>
        /// 位移收口 <c>TraversalRuntime.EffectiveDashDistance</c> 必须：①取效果段倍率（类型无关的
        /// TuneInvestmentRuntime.DamageMultiplier）；②把倍率交给 Core 的**三参** ScaleDashDistance（地板在 Core 里、
        /// 作用于缩放后）。<c>SkillDashSweep</c> 走同一函数 ⇒ 自动生效（不另加乘区）。
        /// </summary>
        [Fact]
        public void SourceLock_DashDistanceMultipliesTuneMultiplier()
        {
            string traversal = ReadSource("src", "TraversalRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(traversal,
                "internal static float EffectiveDashDistance(SkillExecutionContext ctx)");

            Assert.Contains("TuneInvestmentRuntime.DamageMultiplier(ctx.Soul, ctx.Skill)", body, StringComparison.Ordinal);
            Assert.Contains("TraversalRules.ScaleDashDistance(baseDistanceMeters, ringCoefficient, tuneMultiplier)",
                body, StringComparison.Ordinal);
            // 旧两参调用必须消失（留着就是「精调对位移不生效」）
            Assert.DoesNotContain("TraversalRules.ScaleDashDistance(baseDistanceMeters, ringCoefficient);",
                body, StringComparison.Ordinal);
        }

        /// <summary>
        /// 治疗载荷执行必须：①按 Core 分类只对「治疗型」生效；②把效果段投入转成倍率乘到 add 上；
        /// ③乘在溢出转护盾之**前**（三者都写在 ExecuteHealResource 体内）。
        /// </summary>
        [Fact]
        public void SourceLock_HealExecutorScalesBeforeOverflow()
        {
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            string body = SourceLockKit.ExtractMethodBody(executor, "private static int ExecuteHealResource");

            Assert.Contains("TuneInvestmentRules.ClassifyForTune(ctx.Plan) == TuneSkillKind.Heal",
                body, StringComparison.Ordinal);
            // 取技口必须是回退版（赋能命中路径 ctx.Skill 为空，用 ctx.Skill 会让赋能型回复恒 1f）
            Assert.Contains("LearnedSkill tuneSkill = TuneInvestmentRuntime.TuneSkillOf(ctx);",
                body, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRuntime.DamageInvestmentOf(ctx.Soul, tuneSkill)",
                body, StringComparison.Ordinal);
            // 三条资源分支（hp / spirit / stamina）都必须乘
            Assert.Equal(3, CountOf(body, "TuneInvestmentRules.ScaleEffectAmount(add, effectInvestment)"));

            int scale = body.IndexOf("TuneInvestmentRules.ScaleEffectAmount(add, effectInvestment)", StringComparison.Ordinal);
            Assert.True(scale >= 0, "治疗量必须乘效果段倍率");
            // R3a2：`overflow`（过量治疗转护盾）机制已删 ⇒ 溢出转盾的算后接线整段消失
            Assert.DoesNotContain("SkillFieldRules.OverflowToShieldAmount(", body);

            // 持续回血口径写进注释：倍率作用于总量（tick 分摊与总量乘等价）
            Assert.Contains("Σ(tick × 倍率) = (Σtick) × 倍率", body, StringComparison.Ordinal);
        }

        /// <summary>dd_tune list 必须带类型列（端内验证分类用；词表仍归 Core.KindLabel）。</summary>
        [Fact]
        public void SourceLock_ConsoleListShowsKind()
        {
            string console = ReadSource("src", "ConsoleCommands.cs");
            string body = SourceLockKit.ExtractMethodBody(console, "private static void DdTuneList(Terminal t, SoulState s)");
            Assert.Contains("TuneInvestmentRuntime.KindOf(k)", body, StringComparison.Ordinal);
            Assert.Contains("\" kind=\" + TuneInvestmentRules.KindLabel(kind)", body, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRules.HasEffectSegment(kind)", body, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 五、面板源码锁（按类型分支 / Unsupported 不渲染效果段 / 显示名与单位锚点）
        // ============================================================================================

        /// <summary>
        /// 锁 A：面板按类型分支 —— 类型取口、段名为 Core 单源、三型三口径的读数各自转调运行时预览函数。
        /// </summary>
        [Fact]
        public void PanelLock_BranchesByKind()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "TunePanel.cs"));

            Assert.Contains("TuneInvestmentRuntime.KindOf(skill)", code, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRules.HasEffectSegment(kind)", code, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRules.EffectSegmentLabel(kind)", code, StringComparison.Ordinal);

            string stats = SourceLockKit.ExtractMethodBody(code,
                "private static string FormatEffectStats(SoulState soul, LearnedSkill skill, TuneSkillKind kind)");
            Assert.Contains("TuneInvestmentRules.PercentDeltaText(multiplier)", stats, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRuntime.TryDashDistancePreview(soul, skill, out beforeMeters, out afterMeters)",
                stats, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRuntime.TryHealAmountPreview(soul, skill, out beforeAmount, out afterAmount)",
                stats, StringComparison.Ordinal);
            Assert.Contains("TuneSkillKind.Displacement", stats, StringComparison.Ordinal);
            Assert.Contains("TuneSkillKind.Heal", stats, StringComparison.Ordinal);
            // 伤害型仍是「倍数」读数（既有显示不变）
            Assert.Contains("\"倍\"", stats, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁 B：未支持类型**不渲染效果段**（整行节点停活 + 原位置改显灰字提示），且提示文案逐字。
        /// 锚点必须是「按 showEffect 切换」这个条件本身（写成 SetActive(true) 就是恒显示）。
        /// </summary>
        [Fact]
        public void PanelLock_UnsupportedHidesEffectSegment()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "TunePanel.cs"));

            Assert.Contains("node.SetActive(showEffect)", code, StringComparison.Ordinal);
            Assert.Contains("row.EffectHintText.gameObject.SetActive(!showEffect)", code, StringComparison.Ordinal);
            // 逐字文案（tests 只引用 Core，故这里按字面量锁；改字必须同步改本行 = 有意为之）
            Assert.Contains("\"本技能暂不支持效果强化（仅可调 CD）\"", code, StringComparison.Ordinal);

            // 效果段的 7 个节点（段名 + 4 枚步进键 + 数值 + 读数）全部登记进停活集合
            string buildRow = SourceLockKit.ExtractMethodBody(code, "private Row BuildRow(LearnedSkill skill)");
            Assert.Equal(7, CountOf(buildRow, "row.EffectNodes.Add("));
            Assert.Contains("row.EffectHintText.gameObject.SetActive(false)", buildRow, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁 C：四类显示名/单位一律不硬编码在 UI 里 —— 面板源码（剥注释）不得出现「距离 / 治疗量 / 未支持」，
        /// 单位锚点「米」与「（基础 」括号格式必须存在（位移/治疗行的读数形状）。
        /// </summary>
        [Fact]
        public void PanelLock_NoHardcodedKindLabels()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "TunePanel.cs"));

            Assert.Empty(HardcodedKindLabelHits(code));

            // 单位/括号锚点：位移行「（基础 12 米 → 15.6 米）」，治疗行「（基础 45 → 58.5）」
            Assert.Contains("\" 米 → \"", code, StringComparison.Ordinal);
            Assert.Contains("\" 米）\"", code, StringComparison.Ordinal);
            Assert.Contains("\"（基础 \"", code, StringComparison.Ordinal);
            Assert.Contains("\" → \"", code, StringComparison.Ordinal);

            // 底部规则行必须说明「效果段对三类各是什么」（词表同样来自 Core）
            string hint = SourceLockKit.ExtractMethodBody(code, "private static string BuildRuleHint()");
            Assert.Contains("TuneInvestmentRules.KindLabel(TuneSkillKind.Damage)", hint, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRules.KindLabel(TuneSkillKind.Displacement)", hint, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRules.KindLabel(TuneSkillKind.Heal)", hint, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRules.EffectSegmentLabel(TuneSkillKind.Displacement)", hint, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRules.EffectSegmentLabel(TuneSkillKind.Heal)", hint, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁 D（变异自证）：把新锁的锚点逐个打坏，检测器必须发声 —— 否则上面三条只是在断言「文本没被删」。
        /// </summary>
        [Fact]
        public void PanelLock_MutationsAreCaught()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "TunePanel.cs"));

            // M1：效果段恒显示（丢掉类型分支）⇒ 「node.SetActive(showEffect)」锚点不再命中
            string m1 = code.Replace("node.SetActive(showEffect)", "node.SetActive(true)");
            Assert.NotEqual(code, m1);
            Assert.DoesNotContain("node.SetActive(showEffect)", m1);

            // M2：提示与效果段同时显示（去掉互斥取反）⇒ 取反锚点不再命中
            string m2 = code.Replace("row.EffectHintText.gameObject.SetActive(!showEffect)",
                "row.EffectHintText.gameObject.SetActive(true)");
            Assert.NotEqual(code, m2);
            Assert.DoesNotContain("row.EffectHintText.gameObject.SetActive(!showEffect)", m2);

            // M3：把段名硬编码进 UI ⇒ 负向锁（HardcodedKindLabelHits）必须抓住
            string m3 = code + "\n// inject\nstring label = \"治疗量\";";
            Assert.NotEmpty(HardcodedKindLabelHits(m3));
            string m3b = code + "\n// inject\nstring label = \"距离\";";
            Assert.NotEmpty(HardcodedKindLabelHits(m3b));

            // 反向：原始文本三条都干净
            Assert.Contains("node.SetActive(showEffect)", code, StringComparison.Ordinal);
            Assert.Contains("row.EffectHintText.gameObject.SetActive(!showEffect)", code, StringComparison.Ordinal);
            Assert.Empty(HardcodedKindLabelHits(code));
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        /// <summary>
        /// UI 层出现这些字样即为「硬编码类型/段名」—— 段名与类型名必须来自 Core
        /// （EffectSegmentLabel / KindLabel），UI 另写一份就是第二份词表。
        /// </summary>
        private static readonly string[] HardcodedKindLabels = { "距离", "治疗量", "未支持" };

        /// <summary>返回命中列表（原始面板文本应为空；注入一条硬编码必须被抓住 ⇒ 检测器非空转）。</summary>
        private static List<string> HardcodedKindLabelHits(string code)
        {
            var hits = new List<string>();
            if (string.IsNullOrEmpty(code)) return hits;
            for (int i = 0; i < HardcodedKindLabels.Length; i++)
            {
                if (code.IndexOf(HardcodedKindLabels[i], StringComparison.Ordinal) >= 0) hits.Add(HardcodedKindLabels[i]);
            }
            return hits;
        }

        private static Dictionary<string, SkillDefV3> s_baseline;

        /// <summary>内置库按 id 建表（与 SkillBaselineFileTests 同一条解析链；一次读取多次复用）。</summary>
        private static Dictionary<string, SkillDefV3> BaselineById()
        {
            if (s_baseline != null) return s_baseline;
            var map = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);
            List<SkillDefV3> defs = new List<SkillDefV3>(BaselineDefs());
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                if (!map.ContainsKey(def.SkillId)) map[def.SkillId] = def;
            }
            s_baseline = map;
            return map;
        }

        private static SkillDefV3 BaselineDef(string skillId)
        {
            SkillDefV3 def;
            Assert.True(BaselineById().TryGetValue(skillId, out def), "内置库缺少技能：" + skillId);
            return def;
        }

        private static IReadOnlyList<SkillDefV3> BaselineDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json");
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：" + result.Status + " " + result.Error);
            return result.Defs;
        }

        private static SkillPrimitivePlan PlanOf(string skillId)
        {
            SkillDefV3 def = BaselineDef(skillId);
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), "编译失败 " + skillId + "：" + error);
            return plan;
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
