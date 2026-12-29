using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 片 3b 模型 / 稀疏 JSON 锁（规格 spec-forge-ui-w3b-schema-2026-12-09.md §4）
    // 锁面：
    //   M3a 稀疏形态：整库「解析 → 写出」逐字节恒等（verbatim 策略的硬证明）+ 单行/Ordinal/无 BOM/无尾换行
    //   M3b 新增键稀疏：块级 timing 缺省不写、非缺省才写
    //   M6  枚举闭集：7/4/4 == 片 1 meta 三组下拉；删除值禁入；world_terrain 不在枚举（M-C 隐藏通道）
    //   M8  源码锁：新文件禁引用 SkillDefV3Downcast / ShallowCopy（禁降型链合成）
    //   默认表：ForgeModelDefaults 与片 1 meta 的 Default 列逐项同值（新增键稀疏判定的单源证明）
    //   五层往返：合成定义 ToJson → TryFromJson → ToJson 恒等；passive 分支 verbatim 视图
    // 本类只读仓库内文件与静态表，不写盘；无静态可变状态 ⇒ 不挂 [Collection]。
    // ============================================================================================
    public sealed class ForgeSkillModelTests
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        // ---- M3a：整库 verbatim 往返（片 3b 稀疏策略的硬证明） ----

        [Fact]
        public void M3a_Library_ParseThenWrite_IsByteIdentical()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            string raw = Utf8NoBom.GetString(File.ReadAllBytes(path));

            List<ForgeJsonValue> defs;
            int version;
            string error;
            Assert.True(ForgeSkillJson.TryParseLibrary(raw, out defs, out version, out error), "解析失败: " + error);
            Assert.Equal(1562, defs.Count);
            // 片 4a-2 搬库：随包库换成 v4 五层模型库，顶层 version = 2
            Assert.Equal(2, version);

            string rewritten = ForgeSkillJson.SerializeLibrary(defs, version);
            Assert.Equal(raw.Length, rewritten.Length);
            Assert.True(string.Equals(raw, rewritten, StringComparison.Ordinal),
                "整库「解析 → 写出」必须逐字节恒等（verbatim 保真）；长度 原=" + raw.Length + " 新=" + rewritten.Length);
        }

        [Fact]
        public void M3a_Library_Shape_IsSingleLineOrdinalNoBomNoTrailingNewline()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            byte[] bytes = File.ReadAllBytes(path);
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
                "内置库必须 UTF-8 无 BOM");
            string raw = Utf8NoBom.GetString(bytes);
            Assert.DoesNotContain("\r", raw);
            Assert.DoesNotContain("\n", raw);
            Assert.StartsWith("{\"skills\":[", raw);
            Assert.EndsWith("\"version\":2}", raw);

            // 每条定义内部键序 = Ordinal 升序（现有库形态；写出侧靠 ForgeJsonValue.WriteTo 排序保持）
            List<ForgeJsonValue> defs;
            int version;
            string error;
            Assert.True(ForgeSkillJson.TryParseLibrary(raw, out defs, out version, out error));
            for (int i = 0; i < defs.Count; i++)
            {
                List<string> keys = defs[i].MemberKeys();
                for (int k = 1; k < keys.Count; k++)
                {
                    Assert.True(string.CompareOrdinal(keys[k - 1], keys[k]) < 0,
                        "定义 " + defs[i].StringOr("skill_id", "?") + " 的键序非 Ordinal 升序：" + keys[k - 1] + " → " + keys[k]);
                }
            }
        }

        // ---- M3b：块级 timing 稀疏 ----

        [Fact]
        public void M3b_EffectTiming_DefaultOmitted_NonDefaultWritten()
        {
            var block = new ForgeEffectBlock(ForgeJsonValue.NewObject());
            block.Node.SetString("kind", "damage");

            block.SetTiming(ForgeModelDefaults.EffectTiming);
            Assert.False(block.Node.Has("timing"), "缺省时机（on_cast）不得写键");
            Assert.Equal("on_cast", block.Timing);

            block.SetTiming("per_tick");
            Assert.True(block.Node.Has("timing"));
            Assert.Equal("per_tick", block.Timing);

            block.SetTiming("on_cast");
            Assert.False(block.Node.Has("timing"), "改回缺省必须删键（稀疏形态）");
        }

        /// <summary>
        /// 片 4a-1（A6-R）：SetTimingExplicit 绕开「值==缺省 ⇒ 删键」，即使 on_cast 也保留 JSON 键。
        /// 存在意义：运行期 zone 缺省 = 每跳全量（旧行为），而模型层缺省 = on_cast——只有键存在才能钉死「施放一次」。
        /// </summary>
        [Fact]
        public void M3b_EffectTiming_ExplicitWrite_KeepsDefaultKey()
        {
            var block = new ForgeEffectBlock(ForgeJsonValue.NewObject());
            block.Node.SetString("kind", "apply_buff");

            block.SetTimingExplicit("on_cast");
            Assert.True(block.Node.Has("timing"), "显式写键形态必须保留 timing 键（即使值 == 缺省）");
            Assert.Equal("on_cast", block.Node.StringOr("timing", ""));
            Assert.Equal("on_cast", block.Timing);

            block.SetTimingExplicit("per_tick");
            Assert.Equal("per_tick", block.Node.StringOr("timing", ""));

            // 空串 ⇒ 回落缺省值但仍写键（禁写出空字符串 wire）
            block.SetTimingExplicit("");
            Assert.Equal("on_cast", block.Node.StringOr("timing", ""));
        }

        // ---- M6：枚举闭集与片 1 meta / 片 2 矩阵三方同源 ----

        [Fact]
        public void M6_EnumClosedSets_Are7_4_4_AndMatchMetaTable()
        {
            Assert.Equal(7, ForgeModelVocabulary.TargetWires.Count);
            Assert.Equal(4, ForgeModelVocabulary.TriggerWires.Count);
            Assert.Equal(4, ForgeModelVocabulary.DeliveryWires.Count);

            Assert.Equal(ForgeTargetDeliveryMatrix.Targets, ForgeModelVocabulary.TargetWires);
            // 模块组装化批 B4：**面板可选面 ≠ v4 定义闭集**（这一对刻意不再相等）：
            //   面板/矩阵 5 值（含「自身位移」）；v4 定义闭集仍 4 值——v4 里 dash 由
            //   `payloads[{kind:"dash"}]` 承载（迁移器 ApplyDash 造块 / 适配器 TakeFirst(effects,"dash") 逆合成），
            //   `delivery.kind` 从不写 dash_move。
            Assert.Equal(5, ForgeTargetDeliveryMatrix.Deliveries.Count);
            Assert.Equal(new[] { "dash_move" },
                DeliveriesDelta());
            Assert.Empty(VocabularyDelta());

            Assert.Equal("self", ForgeModelVocabulary.WireOf(ForgeTargeting.Self));
            Assert.Equal("enemy_line", ForgeModelVocabulary.WireOf(ForgeTargeting.EnemyLine));
            Assert.Equal("instant", ForgeModelVocabulary.WireOf(ForgeTrigger.Instant));
            Assert.Equal("reactive_window", ForgeModelVocabulary.WireOf(ForgeTrigger.ReactiveWindow));
            Assert.Equal("chain_jump", ForgeModelVocabulary.WireOf(ForgeDelivery.ChainJump));

            Assert.Equal(MetaEnumWires("target", "kind"), new List<string>(ForgeModelVocabulary.TargetWires));
            Assert.Equal(MetaEnumWires("trigger", "kind"), new List<string>(ForgeModelVocabulary.TriggerWires));
            Assert.Equal(MetaEnumWires("delivery.common", "kind"), new List<string>(ForgeTargetDeliveryMatrix.Deliveries));
        }

        [Fact]
        public void M6_RemovedValues_AreNotAccepted()
        {
            // 删除值禁入（§2.2 枚举删除：multi_hit/chain_jump(trigger 侧无)/none/swing_launch/dash_move/toggle/either）
            ForgeDelivery parsed;
            Assert.False(ForgeModelVocabulary.TryParseDelivery("dash_move", out parsed));
            Assert.False(ForgeModelVocabulary.TryParseDelivery("multi_hit", out parsed));
            Assert.False(ForgeModelVocabulary.TryParseDelivery("swing_launch", out parsed));
            Assert.False(ForgeModelVocabulary.TryParseDelivery("toggle", out parsed));
            Assert.False(ForgeModelVocabulary.TryParseDelivery("none", out parsed));
            Assert.False(ForgeModelVocabulary.TryParseDelivery("empower", out parsed));
            Assert.False(ForgeModelVocabulary.TryParseDelivery("channel_hold", out parsed));
            Assert.False(ForgeModelVocabulary.TryParseDelivery("reactive_window", out parsed));

            ForgeTrigger trigger;
            Assert.False(ForgeModelVocabulary.TryParseTrigger("swing_launch", out trigger));
            Assert.False(ForgeModelVocabulary.TryParseTrigger("none", out trigger));
            Assert.False(ForgeModelVocabulary.TryParseTrigger("dash_move", out trigger));

            // chain_jump 仍是投送合法值（只是库里 0 条）
            Assert.True(ForgeModelVocabulary.TryParseDelivery("chain_jump", out parsed));
            Assert.Equal(ForgeDelivery.ChainJump, parsed);
        }

        [Fact]
        public void M6_HiddenWorldTerrain_IsNotInTargetEnum()
        {
            Assert.DoesNotContain("world_terrain", new List<string>(ForgeModelVocabulary.TargetWires));
            ForgeTargeting kind;
            Assert.False(ForgeModelVocabulary.TryParseTargeting("world_terrain", out kind),
                "world_terrain 必须走隐藏 verbatim 通道，不得进 7 值枚举（M-C）");
            Assert.True(ForgeModelVocabulary.IsHiddenTargeting("world_terrain"));
            Assert.False(ForgeModelVocabulary.IsHiddenTargeting("self"));
        }

        // ---- 默认表：与片 1 meta 的 Default 列逐项同值 ----

        [Fact]
        public void Defaults_MatchPiece1MetaDefaultColumn()
        {
            // 数字缺省
            AssertMetaDefault("trigger", "duration", ForgeJsonValue.FormatNumber(ForgeModelDefaults.TriggerDuration));
            AssertMetaDefault("trigger", "drain_per_sec", ForgeJsonValue.FormatNumber(ForgeModelDefaults.TriggerDrainPerSec));
            AssertMetaDefault("trigger", "window_time", ForgeJsonValue.FormatNumber(ForgeModelDefaults.TriggerWindowTime));
            AssertMetaDefault("trigger", "window_count", ForgeJsonValue.FormatNumber(ForgeModelDefaults.TriggerWindowCount));
            AssertMetaDefault("trigger", "hit_radius", ForgeJsonValue.FormatNumber(ForgeModelDefaults.TriggerHitRadius));
            AssertMetaDefault("trigger", "bounce_count", ForgeJsonValue.FormatNumber(ForgeModelDefaults.TriggerBounceCount));
            AssertMetaDefault("trigger", "bounce_radius", ForgeJsonValue.FormatNumber(ForgeModelDefaults.TriggerBounceRadius));
            AssertMetaDefault("trigger", "terrain_mult", ForgeJsonValue.FormatNumber(ForgeModelDefaults.TriggerTerrainMult));
            AssertMetaDefault("trigger", "homing", ForgeJsonValue.FormatNumber(ForgeModelDefaults.TriggerHoming));
            AssertMetaDefault("trigger", "window", ForgeJsonValue.FormatNumber(ForgeModelDefaults.TriggerWindow));
            AssertMetaDefault("trigger", "charges", ForgeJsonValue.FormatNumber(ForgeModelDefaults.TriggerCharges));

            AssertMetaDefault("delivery.zone", "radius", ForgeJsonValue.FormatNumber(ForgeModelDefaults.ZoneRadius));
            AssertMetaDefault("delivery.zone", "duration", ForgeJsonValue.FormatNumber(ForgeModelDefaults.ZoneDuration));
            AssertMetaDefault("delivery.zone", "tick_interval", ForgeJsonValue.FormatNumber(ForgeModelDefaults.ZoneTickInterval));
            AssertMetaDefault("delivery.zone", "drain_spirit_pct", ForgeJsonValue.FormatNumber(ForgeModelDefaults.ZoneDrainPct));

            AssertMetaDefault("delivery.projectile", "speed", ForgeJsonValue.FormatNumber(ForgeModelDefaults.ProjectileSpeed));
            AssertMetaDefault("delivery.projectile", "hit_radius", ForgeJsonValue.FormatNumber(ForgeModelDefaults.ProjectileHitRadius));
            AssertMetaDefault("delivery.projectile", "count", ForgeJsonValue.FormatNumber(ForgeModelDefaults.ProjectileCount));
            AssertMetaDefault("delivery.projectile", "spawn_height", ForgeJsonValue.FormatNumber(ForgeModelDefaults.ProjectileSpawnHeight));
            AssertMetaDefault("delivery.projectile", "scale", ForgeJsonValue.FormatNumber(ForgeModelDefaults.ProjectileScale));
            AssertMetaDefault("delivery.projectile", "splash_radius", ForgeJsonValue.FormatNumber(ForgeModelDefaults.ProjectileSplashRadius));
            // 批 C P3c：interval 补 meta 行（引导齐射间隔，万剑归宗弹速命脉）
            AssertMetaDefault("delivery.projectile", "interval", ForgeJsonValue.FormatNumber(ForgeModelDefaults.ProjectileInterval));

            AssertMetaDefault("delivery.chain", "count", ForgeJsonValue.FormatNumber(ForgeModelDefaults.ChainCount));
            AssertMetaDefault("delivery.chain", "radius", ForgeJsonValue.FormatNumber(ForgeModelDefaults.ChainRadius));

            AssertMetaDefault("effect.dash", "distance", ForgeJsonValue.FormatNumber(ForgeModelDefaults.DashDistance));
            AssertMetaDefault("effect.dash", "speed", ForgeJsonValue.FormatNumber(ForgeModelDefaults.DashSpeed));
            AssertMetaDefault("effect.dash", "return_window", ForgeJsonValue.FormatNumber(ForgeModelDefaults.DashReturnWindow));

            // 字符串缺省
            AssertMetaDefault("trigger", "drain_resource", ForgeModelDefaults.TriggerDrainResource);
            AssertMetaDefault("trigger", "move_policy", ForgeModelDefaults.TriggerMovePolicy);
            AssertMetaDefault("trigger", "release_mode", ForgeModelDefaults.TriggerReleaseMode);
            AssertMetaDefault("trigger", "trigger_point", ForgeModelDefaults.TriggerPoint);
            AssertMetaDefault("trigger", "window_type", ForgeModelDefaults.TriggerWindowType);
            AssertMetaDefault("trigger", "hit_timing", ForgeModelDefaults.TriggerHitTiming);
            AssertMetaDefault("delivery.zone", "trigger_on_enter", ForgeModelDefaults.ZoneTriggerOnEnter);
            AssertMetaDefault("delivery.projectile", "shape_kind", ForgeModelDefaults.ProjectileShapeKind);
            AssertMetaDefault("delivery.projectile", "shape", ForgeModelDefaults.ProjectileShape);
            AssertMetaDefault("delivery.projectile", "orbit_facing", ForgeModelDefaults.ProjectileOrbitFacing);
            AssertMetaDefault("effect.dash", "mode", ForgeModelDefaults.DashMode);
            AssertMetaDefault("effect.dash", "distance_mode", ForgeModelDefaults.DashDistanceMode);
            AssertMetaDefault("effect.dash", "destination_mode", ForgeModelDefaults.DashDestinationMode);
            AssertMetaDefault("effect.dash", "form", ForgeModelDefaults.DashForm);
            AssertMetaDefault("effect.common", "timing", ForgeModelDefaults.EffectTiming);
        }

        // ---- 五层往返 ----

        [Fact]
        public void Definition_FiveLayer_RoundTrip_IsStable_AndKeepsVerbatimRootKeys()
        {
            // 根层含一个「老库写出的缺省值」与一个 4.5 的浮点 token：verbatim 必须原样保留
            var node = ForgeJsonValue.NewObject();
            node.SetString("type", "active");
            node.SetString("skill_id", "W99_A01a");
            node.SetNumber("def_version", 4);
            node.SetString("min_ring", "1");
            node.Set("dmg_scale", ForgeJsonValue.FromNumberToken("4.5"));
            node.SetString("targeting", "enemy_circle_self");
            node.Set("target_params", ForgeJsonValue.NewObject());
            node.Set("trigger", ForgeJsonValue.NewObject().SetString("kind", "instant"));
            node.Set("delivery", ForgeJsonValue.NewObject().SetString("kind", "instant"));
            node.Set("payloads", ForgeJsonValue.NewArray());

            ForgeSkillDefinition def;
            string error;
            Assert.True(ForgeSkillDefinition.TryFromJson(node, out def, out error), error);
            Assert.Equal(ForgeSkillKind.Active, def.Kind);
            Assert.Equal("W99_A01a", def.SkillId);
            Assert.Equal(ForgeTargeting.EnemyCircleSelf, def.Target.Kind);
            Assert.Equal(ForgeTrigger.Instant, def.Trigger.Kind);
            Assert.Equal(ForgeDelivery.Instant, def.Delivery.Kind);
            Assert.Empty(def.Effects);

            string first = def.ToJson().ToJson();
            var again = ForgeSkillDefinition.TryFromJson(def.ToJson(), out ForgeSkillDefinition def2, out error);
            Assert.True(again, error);
            Assert.Equal(first, def2.ToJson().ToJson());
            Assert.Contains("\"dmg_scale\":4.5", first);
            Assert.Contains("\"min_ring\":\"1\"", first);

            // 目标层隐藏值：world_terrain 原样写出、不进枚举
            def.Target.HiddenKindWire = ForgeModelVocabulary.HiddenTargetWorldTerrain;
            Assert.Equal("world_terrain", def.Target.KindWire);
            Assert.Contains("\"targeting\":\"world_terrain\"", def.ToJson().ToJson());
        }

        [Fact]
        public void Definition_Passive_KeepsVerbatimKeys_AndTypedViews()
        {
            var node = ForgeJsonValue.NewObject();
            node.SetString("type", "passive");
            node.SetNumber("def_version", 4);
            node.SetString("skill_id", "W99_P01a");
            node.SetString("trigger", "on_hit");
            node.SetString("mode", "conditional");
            node.SetString("scope_tag", "self");
            node.Set("passive_effects", ForgeJsonValue.NewObject().SetNumber("damage_pct", 8));
            node.Set("passive_condition", ForgeJsonValue.NewObject().SetNumber("hp_pct", 50));

            ForgeSkillDefinition def;
            string error;
            Assert.True(ForgeSkillDefinition.TryFromJson(node, out def, out error), error);
            Assert.True(def.IsPassive);
            Assert.Null(def.Target);
            Assert.Null(def.Trigger);
            Assert.Null(def.Delivery);
            Assert.Empty(def.Effects);

            Assert.Equal("on_hit", def.Passive.TriggerWire);
            Assert.Equal("conditional", def.Passive.HiddenMode);
            Assert.Equal("self", def.Passive.ScopeTag);
            Assert.Equal(8, def.Passive.EffectsNode.NumberOr("damage_pct", 0));
            Assert.Equal(50, def.Passive.ConditionNode.NumberOr("hp_pct", 0));

            // passive 不改键值（§2.3）：写出后与新节点语义等价
            Assert.Equal(node.ToCanonicalText(), def.ToJson().ToCanonicalText());
        }

        [Fact]
        public void Definition_RejectsLegacyDeliveryString()
        {
            var node = ForgeJsonValue.NewObject();
            node.SetString("type", "active");
            node.SetString("skill_id", "W99_A01a");
            node.SetNumber("def_version", 4);
            node.SetString("targeting", "self");
            node.SetString("delivery", "instant"); // 旧 V3 形态：字符串
            node.Set("trigger", ForgeJsonValue.NewObject().SetString("kind", "instant"));

            ForgeSkillDefinition def;
            string error;
            Assert.False(ForgeSkillDefinition.TryFromJson(node, out def, out error));
            Assert.Contains("delivery", error);
        }

        [Fact]
        public void Definition_RejectsUnknownKind_AndOldDefVersion()
        {
            var node = ForgeJsonValue.NewObject();
            node.SetString("type", "active");
            node.SetString("skill_id", "W99_A01a");
            node.SetNumber("def_version", 3);
            node.SetString("targeting", "self");
            node.Set("trigger", ForgeJsonValue.NewObject().SetString("kind", "instant"));
            node.Set("delivery", ForgeJsonValue.NewObject().SetString("kind", "instant"));

            ForgeSkillDefinition def;
            string error;
            Assert.False(ForgeSkillDefinition.TryFromJson(node, out def, out error));
            Assert.Contains("def_version", error);
        }

        // ---- helpers ----

        private static void AssertMetaDefault(string layer, string field, string expected)
        {
            var rows = ForgeFieldMetaTable.ForLayer(layer);
            ForgeFieldMeta hit = null;
            for (int i = 0; i < rows.Count; i++)
            {
                if (string.Equals(rows[i].Field, field, StringComparison.Ordinal)) { hit = rows[i]; break; }
            }
            Assert.True(hit != null, "片 1 meta 缺少 " + layer + "." + field + "（默认表单源不存在）");
            Assert.Equal(expected, hit.Default);
        }

        /// <summary>矩阵投送面 − v4 定义闭集（B4：应恰为 { "dash_move" }）。</summary>
        private static string[] DeliveriesDelta()
        {
            var delta = new List<string>();
            for (int i = 0; i < ForgeTargetDeliveryMatrix.Deliveries.Count; i++)
            {
                string wire = ForgeTargetDeliveryMatrix.Deliveries[i];
                if (!ContainsWire(ForgeModelVocabulary.DeliveryWires, wire)) delta.Add(wire);
            }
            return delta.ToArray();
        }

        /// <summary>v4 定义闭集 − 矩阵投送面（B4：应为空，防词表偷偷多出面板选不到的值）。</summary>
        private static string[] VocabularyDelta()
        {
            var delta = new List<string>();
            for (int i = 0; i < ForgeModelVocabulary.DeliveryWires.Count; i++)
            {
                string wire = ForgeModelVocabulary.DeliveryWires[i];
                if (!ContainsWire(ForgeTargetDeliveryMatrix.Deliveries, wire)) delta.Add(wire);
            }
            return delta.ToArray();
        }

        private static bool ContainsWire(IReadOnlyList<string> list, string wire)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], wire, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static List<string> MetaEnumWires(string layer, string field)
        {
            var rows = ForgeFieldMetaTable.ForLayer(layer);
            for (int i = 0; i < rows.Count; i++)
            {
                if (!string.Equals(rows[i].Field, field, StringComparison.Ordinal)) continue;
                var wires = new List<string>(rows[i].EnumValues.Length);
                for (int k = 0; k < rows[i].EnumValues.Length; k++) wires.Add(rows[i].EnumValues[k].Wire);
                return wires;
            }
            throw new InvalidOperationException("片 1 meta 缺少 " + layer + "." + field);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
