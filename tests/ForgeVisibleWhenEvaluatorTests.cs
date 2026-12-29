using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // ForgeVisibleWhenEvaluator（片 5a Core 单源求值器）xUnit 锁
    // 锁面：
    //   V1 计数独立复算：76 行非空 VisibleWhen / 30 distinct（禁信摸底 43；zone-follow 新增 follow_caster 条件）+ 全表体检 0 失败
    //   V2 真值表按 distinct 逐条（30 条，每条真/假两例）
    //   V3 层级显示约定（active/passive + effect kind 门控）
    //   V4 两级条件（guide_orbit / orbit_facing）+ 被动受击两行消失
    //   V5 语法体检负例（未知引用/未知枚举值/缺右括号/非 Select 符号比较）
    //   V6 数值比较 / set / unset / 未设参与普通比较的语义
    // 本类只读静态表，不挂 [Collection]（无静态账本消费）。
    // ============================================================================================
    public class ForgeVisibleWhenEvaluatorTests
    {
        // ---- V1 计数 ----

        [Fact]
        public void V1_ConditionCounts_IndependentRecount()
        {
            int rows = 0;
            var distinct = new HashSet<string>(StringComparer.Ordinal);
            foreach (ForgeFieldMeta m in ForgeFieldMetaTable.All)
            {
                if (m.VisibleWhen == null) continue;
                rows++;
                distinct.Add(m.VisibleWhen);
            }
            // 被动平衡批 3b：common 层三行（boost_kind / boost_points / over_absorb_year）加
            // when "common.type = active" ⇒ 条件行 70 → 73；distinct 仍 29（现成字面量，非新表达式）。
            // 批 C P3b：delivery.zone.toggle_origin 加 when "delivery.common.kind = persistent_zone" ⇒ 73 → 74
            //（distinct 仍 29：与 zone 其余行同一句）。
            // D22/F10：delivery.projectile.charge_release 复用同一句通道 when ⇒ 74 → 75（distinct 仍 29）。
            // 区域跟随恢复批（zone-follow）：delivery.zone.follow_caster 用全新 when
            // `delivery.common.kind = persistent_zone && target.kind != enemy_circle_point` ⇒ 75 → 76、distinct 29 → 30。
            // 被动条件细化批（passive-condition-tiering）：passive.include_self 用全新 when `trigger = ally_aura`
            // ⇒ 76 → 77、distinct 30 → 31。
            Assert.Equal(77, rows);
            Assert.Equal(31, distinct.Count);
            Assert.Equal(31, ForgeVisibleWhenEvaluator.DistinctExpressions().Count);
            Assert.Equal(distinct.OrderBy(s => s, StringComparer.Ordinal),
                ForgeVisibleWhenEvaluator.DistinctExpressions().OrderBy(s => s, StringComparer.Ordinal));

            List<string> failures;
            Assert.Equal(0, ForgeVisibleWhenEvaluator.ValidateTable(out failures));
            Assert.Empty(failures);
        }

        // ---- V2 真值表（30 distinct 逐条） ----

        [Fact]
        public void V2_TruthTable_AllDistinctExpressions()
        {
            // 每条：表达式 | 归属层 | 真例赋值 | 假例赋值（赋值串 "层|字段|值"，空串 = 不动）
            var rows = new[]
            {
                Row("delivery.common.kind = projectile", "delivery.projectile",
                    "delivery.common|kind|projectile", "delivery.common|kind|instant"),
                Row("kind = empower", "trigger", "trigger|kind|empower", "trigger|kind|instant"),
                Row("delivery.common.kind = persistent_zone", "delivery.zone",
                    "delivery.common|kind|persistent_zone", "delivery.common|kind|projectile"),
                Row("kind = channel_hold", "trigger", "trigger|kind|channel_hold", "trigger|kind|empower"),
                Row("kind != self", "target", "target|kind|enemy_cone", "target|kind|self"),
                Row("stat = death_ward", "effect.apply_buff",
                    "effect.apply_buff|stat|death_ward", "effect.apply_buff|stat|damage_pct"),
                Row("kind = enemy_circle_point", "target",
                    "target|kind|enemy_circle_point", "target|kind|enemy_cone"),
                Row("common.type = passive", "passive", "common|type|passive", "common|type|active"),
                Row("common.type = active", "target", "common|type|active", "common|type|passive"),
                Row("stat = hit_immune", "effect.apply_buff", "effect.apply_buff|stat|hit_immune", "effect.apply_buff|stat|damage_pct"),
                Row("kind = reactive_window && common.type = active", "trigger",
                    "trigger|kind|reactive_window;common|type|active", "trigger|kind|reactive_window;common|type|passive"),
                Row("kind = enemy_line", "target", "target|kind|enemy_line", "target|kind|enemy_cone"),
                Row("delivery.common.kind = chain_jump", "delivery.chain",
                    "delivery.common|kind|chain_jump", "delivery.common|kind|projectile"),
                Row("trigger = hp_below", "passive", "passive|trigger|hp_below", "passive|trigger|none"),
                Row("stat2 != unset", "effect.apply_buff",
                    "effect.apply_buff|stat2|fire_res_pct", "effect.apply_buff|stat2|"),
                Row("stat in [slow,vuln,armor_break]", "effect.apply_debuff",
                    "effect.apply_debuff|stat|vuln", "effect.apply_debuff|stat|stun"),
                Row("mode = step", "effect.dash", "effect.dash|mode|step", "effect.dash|mode|instant"),
                Row("kind in [enemy_front_single,enemy_cone,enemy_line,enemy_circle_point]", "target",
                    "target|kind|enemy_circle_point", "target|kind|self"),
                Row("kind in [enemy_cone,enemy_front_single]", "target",
                    "target|kind|enemy_front_single", "target|kind|enemy_line"),
                Row("kind in [enemy_circle_self,enemy_circle_point,allies_radius]", "target",
                    "target|kind|allies_radius", "target|kind|enemy_line"),
                Row("kind = reactive_window", "trigger", "trigger|kind|reactive_window", "trigger|kind|instant"),
                Row("kind = empower && window_type = time", "trigger",
                    "trigger|kind|empower;trigger|window_type|time", "trigger|kind|empower;trigger|window_type|count"),
                Row("kind = empower && window_type = count", "trigger",
                    "trigger|kind|empower;trigger|window_type|count", "trigger|kind|empower;trigger|window_type|time"),
                Row("execute = 1", "effect.damage", "effect.damage|execute|1", "effect.damage|execute|0"),
                Row("destination_mode != to_marked_point_plain", "effect.dash",
                    "effect.dash|destination_mode|to_aim_point", "effect.dash|destination_mode|to_marked_point_plain"),
                Row("delivery.common.kind = projectile && trigger.kind = channel_hold", "delivery.projectile",
                    "delivery.common|kind|projectile;trigger|kind|channel_hold", "trigger|kind|instant"),
                Row("delivery.common.kind = projectile && guide_orbit = 1", "delivery.projectile",
                    "delivery.common|kind|projectile;delivery.projectile|guide_orbit|1",
                    "delivery.common|kind|projectile;delivery.projectile|guide_orbit|0"),
                Row("delivery.common.kind = projectile && fall = 1", "delivery.projectile",
                    "delivery.common|kind|projectile;delivery.projectile|fall|1",
                    "delivery.common|kind|projectile;delivery.projectile|fall|0"),
                Row("delivery.common.kind = persistent_zone && trigger_on_enter = zone", "delivery.zone",
                    "delivery.common|kind|persistent_zone;delivery.zone|trigger_on_enter|zone", "delivery.zone|trigger_on_enter|trap"),
                Row("delivery.common.kind = persistent_zone && target.kind != enemy_circle_point", "delivery.zone",
                    "delivery.common|kind|persistent_zone;target|kind|enemy_circle_self",
                    "delivery.common|kind|persistent_zone;target|kind|enemy_circle_point"),
                Row("trigger = ally_aura", "passive", "passive|trigger|ally_aura", "passive|trigger|none")
            };
            Assert.Equal(31, rows.Length);

            foreach (var row in rows)
            {
                Assert.True(Evaluate(row.OwnerLayer, row.Expression, row.TrueAssignments),
                    "应为真：" + row.Expression);
                Assert.False(Evaluate(row.OwnerLayer, row.Expression, row.FalseAssignments),
                    "应为假：" + row.Expression);
            }

            // 真值表覆盖 == 表内 distinct（防「只测了自己编的表达式」）
            var tableExpressions = rows.Select(r => r.Expression).OrderBy(s => s, StringComparer.Ordinal).ToArray();
            Assert.Equal(ForgeVisibleWhenEvaluator.DistinctExpressions().OrderBy(s => s, StringComparer.Ordinal).ToArray(),
                tableExpressions);
        }

        // ---- V3 层级显示 ----

        [Fact]
        public void V3_LayerVisibility_ByTypeAndEffectKind()
        {
            ForgeVisibleContext active = ForgeVisibleContext.FromMetaDefaults();   // 缺省 type=active, effect.kind=damage
            Assert.True(ForgeVisibleWhenEvaluator.IsLayerVisible("common", active));
            Assert.True(ForgeVisibleWhenEvaluator.IsLayerVisible("target", active));
            Assert.True(ForgeVisibleWhenEvaluator.IsLayerVisible("trigger", active));
            Assert.True(ForgeVisibleWhenEvaluator.IsLayerVisible("delivery.common", active));
            Assert.True(ForgeVisibleWhenEvaluator.IsLayerVisible("delivery.projectile", active));
            Assert.True(ForgeVisibleWhenEvaluator.IsLayerVisible("effect.common", active));
            Assert.True(ForgeVisibleWhenEvaluator.IsLayerVisible("effect.damage", active));
            Assert.False(ForgeVisibleWhenEvaluator.IsLayerVisible("effect.apply_buff", active));
            Assert.False(ForgeVisibleWhenEvaluator.IsLayerVisible("passive", active));

            active.Set(ForgeFieldMetaTable.LayerEffectCommon, "kind", "apply_buff");
            Assert.True(ForgeVisibleWhenEvaluator.IsLayerVisible("effect.apply_buff", active));
            Assert.False(ForgeVisibleWhenEvaluator.IsLayerVisible("effect.damage", active));

            ForgeVisibleContext passive = ForgeVisibleContext.FromMetaDefaults();
            passive.Set(ForgeFieldMetaTable.LayerCommon, "type", "passive");
            Assert.True(ForgeVisibleWhenEvaluator.IsLayerVisible("passive", passive));
            Assert.False(ForgeVisibleWhenEvaluator.IsLayerVisible("target", passive));
            Assert.False(ForgeVisibleWhenEvaluator.IsLayerVisible("trigger", passive));
            Assert.False(ForgeVisibleWhenEvaluator.IsLayerVisible("delivery.projectile", passive));
            Assert.False(ForgeVisibleWhenEvaluator.IsLayerVisible("effect.damage", passive));
            Assert.True(ForgeVisibleWhenEvaluator.IsLayerVisible("common", passive));

            // 未选块 kind ⇒ 按缺省 damage
            ForgeVisibleContext noKind = ForgeVisibleContext.FromMetaDefaults();
            noKind.Set(ForgeFieldMetaTable.LayerEffectCommon, "kind", "");
            Assert.True(ForgeVisibleWhenEvaluator.IsLayerVisible("effect.damage", noKind));
            Assert.False(ForgeVisibleWhenEvaluator.IsLayerVisible("effect.dot", noKind));
        }

        // ---- V4 两级条件 + 被动受击两行 ----

        [Fact]
        public void V4_TwoLevelConditions_GuideOrbitAndOrbitFacing()
        {
            // guide_orbit 仅 channel_hold（且需 projectile 载体）
            Assert.Equal("delivery.common.kind = projectile && trigger.kind = channel_hold",
                FieldOf("delivery.projectile", "guide_orbit").VisibleWhen);
            ForgeFieldMeta orbitFacing = FieldOf("delivery.projectile", "orbit_facing");
            Assert.Equal("delivery.common.kind = projectile && guide_orbit = 1", orbitFacing.VisibleWhen);

            ForgeVisibleContext baseCtx = PlaneContext("channel_hold", "projectile");
            Assert.True(ForgeVisibleWhenEvaluator.Evaluate("delivery.projectile", FieldOf("delivery.projectile", "guide_orbit").VisibleWhen, baseCtx));
            baseCtx.Set("trigger", "kind", "instant");
            Assert.False(ForgeVisibleWhenEvaluator.Evaluate("delivery.projectile", FieldOf("delivery.projectile", "guide_orbit").VisibleWhen, baseCtx));

            ForgeVisibleContext facingCtx = PlaneContext("channel_hold", "projectile");
            facingCtx.Set("delivery.projectile", "guide_orbit", "0");
            Assert.False(ForgeVisibleWhenEvaluator.Evaluate("delivery.projectile", orbitFacing.VisibleWhen, facingCtx));
            facingCtx.Set("delivery.projectile", "guide_orbit", "1");
            Assert.True(ForgeVisibleWhenEvaluator.Evaluate("delivery.projectile", orbitFacing.VisibleWhen, facingCtx));
        }

        [Fact]
        public void V4b_PassiveReactiveRows_DisappearOnPassiveType()
        {
            string windowWhen = FieldOf("trigger", "window").VisibleWhen;
            string chargesWhen = FieldOf("trigger", "charges").VisibleWhen;
            Assert.Equal("kind = reactive_window && common.type = active", windowWhen);
            Assert.Equal(windowWhen, chargesWhen);

            ForgeVisibleContext activeReactive = PlaneContext("reactive_window", "instant");
            Assert.True(ForgeVisibleWhenEvaluator.Evaluate("trigger", windowWhen, activeReactive));
            Assert.True(ForgeVisibleWhenEvaluator.Evaluate("trigger", chargesWhen, activeReactive));

            // 被动选「受击时」：common.type=passive ⇒ 两行消失
            activeReactive.Set("common", "type", "passive");
            Assert.False(ForgeVisibleWhenEvaluator.Evaluate("trigger", windowWhen, activeReactive));
            Assert.False(ForgeVisibleWhenEvaluator.Evaluate("trigger", chargesWhen, activeReactive));
        }

        // ---- V5 语法体检负例 ----

        [Fact]
        public void V5_CheckSyntax_RejectsBrokenExpressions()
        {
            string error;
            Assert.False(ForgeVisibleWhenEvaluator.CheckSyntax("target", "kind = no_such_value", out error));
            Assert.Contains("枚举值不存在", error);

            Assert.False(ForgeVisibleWhenEvaluator.CheckSyntax("target", "no_such_field = 1", out error));
            Assert.Contains("引用不存在", error);

            Assert.False(ForgeVisibleWhenEvaluator.CheckSyntax("target", "kind in [self,enemy_cone", out error));
            Assert.Contains("右括号", error);

            Assert.False(ForgeVisibleWhenEvaluator.CheckSyntax("target", "radius = abc", out error));
            Assert.Contains("非 Select 字段", error);

            Assert.False(ForgeVisibleWhenEvaluator.CheckSyntax("target", "kind = self &&", out error));
            Assert.Contains("空原子", error);

            Assert.False(ForgeVisibleWhenEvaluator.CheckSyntax("target", "", out error));

            // 合法形态（数字 / set / unset / 全限定 / 同层）
            Assert.True(ForgeVisibleWhenEvaluator.CheckSyntax("trigger", "kind = empower && window_type = time", out error), error);
            Assert.True(ForgeVisibleWhenEvaluator.CheckSyntax("effect.apply_buff", "stat2 != unset", out error), error);
            Assert.True(ForgeVisibleWhenEvaluator.CheckSyntax("delivery.projectile", "delivery.common.kind = projectile && fall = 1", out error), error);
        }

        [Fact]
        public void V5b_Evaluate_InvalidFailsClosed()
        {
            ForgeVisibleContext ctx = ForgeVisibleContext.FromMetaDefaults();
            Assert.False(ForgeVisibleWhenEvaluator.Evaluate("target", "no_such_field = 1", ctx));
            bool visible;
            string error;
            Assert.False(ForgeVisibleWhenEvaluator.TryEvaluate("target", "no_such_field = 1", ctx, out visible, out error));
            Assert.Contains("引用不存在", error);
            Assert.False(ForgeVisibleWhenEvaluator.TryEvaluate("target", "kind = self", null, out visible, out error));
            Assert.Contains("快照", error);
        }

        // ---- V6 语义 ----

        [Fact]
        public void V6_SetUnsetNumericSemantics()
        {
            ForgeVisibleContext ctx = ForgeVisibleContext.FromMetaDefaults();

            // set / unset
            ctx.Set("target", "radius", "8");
            Assert.Equal("8", ctx.Get("target", "radius"));
            Assert.True(ForgeVisibleWhenEvaluator.Evaluate("target", "radius = set", ctx));
            Assert.False(ForgeVisibleWhenEvaluator.Evaluate("target", "radius = unset", ctx));
            Assert.False(ForgeVisibleWhenEvaluator.Evaluate("target", "radius != set", ctx));

            ctx.Set("target", "radius", "");
            Assert.False(ctx.Has("target", "radius"));
            Assert.True(ForgeVisibleWhenEvaluator.Evaluate("target", "radius = unset", ctx));
            Assert.True(ForgeVisibleWhenEvaluator.Evaluate("target", "radius != set", ctx));

            // 数值比较（容差 1e-6）+ 未设参与普通比较按空串
            ctx.Set("effect.damage", "execute", "1");
            Assert.True(ForgeVisibleWhenEvaluator.Evaluate("effect.damage", "execute = 1", ctx));
            Assert.True(ForgeVisibleWhenEvaluator.Evaluate("effect.damage", "execute = 1.0000000001", ctx));
            ctx.Set("target", "kind", "");
            Assert.True(ForgeVisibleWhenEvaluator.Evaluate("target", "kind != self", ctx));
            Assert.False(ForgeVisibleWhenEvaluator.Evaluate("target", "kind in [self,enemy_cone]", ctx));
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private sealed class TruthRow
        {
            public string Expression;
            public string OwnerLayer;
            public string[] TrueAssignments;
            public string[] FalseAssignments;
        }

        private static TruthRow Row(string expression, string ownerLayer, string trueAssignments, string falseAssignments)
        {
            return new TruthRow
            {
                Expression = expression,
                OwnerLayer = ownerLayer,
                TrueAssignments = SplitAssignments(trueAssignments),
                FalseAssignments = SplitAssignments(falseAssignments)
            };
        }

        private static string[] SplitAssignments(string text)
        {
            return string.IsNullOrEmpty(text) ? new string[0] : text.Split(';');
        }

        private static bool Evaluate(string ownerLayer, string expression, string[] assignments)
        {
            ForgeVisibleContext ctx = ForgeVisibleContext.FromMetaDefaults();
            foreach (string assignment in assignments)
            {
                if (assignment.Length == 0) continue;
                string[] parts = assignment.Split('|');
                Assert.Equal(3, parts.Length);
                ctx.Set(parts[0], parts[1], parts[2]);
            }
            bool visible;
            string error;
            Assert.True(ForgeVisibleWhenEvaluator.TryEvaluate(ownerLayer, expression, ctx, out visible, out error), error);
            return visible;
        }

        private static ForgeVisibleContext PlaneContext(string triggerKind, string deliveryKind)
        {
            ForgeVisibleContext ctx = ForgeVisibleContext.FromMetaDefaults();
            ctx.Set(ForgeFieldMetaTable.LayerCommon, "type", "active");
            ctx.Set("trigger", "kind", triggerKind);
            ctx.Set("delivery.common", "kind", deliveryKind);
            return ctx;
        }

        private static ForgeFieldMeta FieldOf(string layer, string field)
        {
            foreach (ForgeFieldMeta m in ForgeFieldMetaTable.All)
            {
                if (m.Layer == layer && m.Field == field) return m;
            }
            throw new InvalidOperationException("字段不存在：" + layer + "/" + field);
        }
    }
}
