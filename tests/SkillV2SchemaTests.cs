using System;
using System.Collections.Generic;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 四张 |-CSV 的强类型原语契约与解析器测试（离线纯核心）
    public sealed class SkillV2SchemaTests
    {
        // ---------- 枚举线序列名：必须与 spec/ADR 逐字一致 ----------

        [Fact]
        public void Targeting_HasEightSpecWireNames_PlusNone()
        {
            Assert.Equal(
                new[] { "self", "allies_radius", "enemy_front_single", "enemy_cone", "enemy_circle_self", "enemy_circle_point", "enemy_line", "world_terrain", "none" },
                SkillV2Enums.TargetingNames);
            Assert.Equal(9, Enum.GetValues(typeof(SkillTargeting)).Length);
        }

        [Fact]
        public void Delivery_HasNineWireNames_MultiHitRetired()
        {
            // legacy 退役批 R3b-2b：`swing_launch`（挥砍释放）真删退役（尾项删，不前移）。
            // legacy 退役批 R4a：`multi_hit`（原序数 1，中段项）**真删并前移**⇒ 枚举 9 项、DeliveryNames 9 值、序数 0..8。
            // 中段删的前移安全性：JSON/CSV 全走 wire 名，src 无 (int)SkillDelivery 持久化/wire ⇒ 无存档/包/CSV 漂移
            // （全仓 `(int)SkillDelivery` 仅本锁使用）。本锁钉死 9 项 wire 名与序数逐位不变。
            Assert.Equal(
                new[]
                {
                    "instant", "projectile", "chain_jump", "dash_move", "persistent_zone",
                    "channel_hold", "reactive_window", "empower", "none"
                },
                SkillV2Enums.DeliveryNames);
            Assert.Equal(9, Enum.GetValues(typeof(SkillDelivery)).Length);

            // 序数锁（R4a 翻面）：9 项 (int) 值逐项 0..8（MultiHit 原 1 已删，其后 8 项各前移 1）。
            // 防未来有人把新形态「插在中间」——那会静默改掉其后各项的序数。
            Assert.Equal(0, (int)SkillDelivery.Instant);
            Assert.Equal(1, (int)SkillDelivery.Projectile);
            Assert.Equal(2, (int)SkillDelivery.ChainJump);
            Assert.Equal(3, (int)SkillDelivery.DashMove);
            Assert.Equal(4, (int)SkillDelivery.PersistentZone);
            Assert.Equal(5, (int)SkillDelivery.ChannelHold);
            Assert.Equal(6, (int)SkillDelivery.ReactiveWindow);
            Assert.Equal(7, (int)SkillDelivery.Empower);
            Assert.Equal(8, (int)SkillDelivery.None);
            for (int i = 0; i < SkillV2Enums.DeliveryNames.Count; i++)
            {
                Assert.Equal(SkillV2Enums.DeliveryNames[i], SkillV2Enums.ToWire((SkillDelivery)i));
            }
        }

        [Fact]
        public void PayloadKind_HasExactlyFourteenSpecWireNames()
        {
            // M8-09：新增 summon（本地剪影召唤，零 ZDO）—— 九个旧效果块一字未动，只在尾部追加。
            // M8-R3-c/D6：再追加 teleport_targets（传送目标，**只登记 schema**，权威执行归 13/14）
            // melee-empower-qi S1：再追加 launch_projectile（第 12 项；前 11 项序数与 wire 名一字不动）
            // C 波 · S6（C6/C7）：再追加 foot_platform / air_jump（第 14/15 项；前 13 项序数与 wire 名一字不动）
            Assert.Equal(
                new[]
                {
                    "damage", "dot", "heal_resource", "apply_buff", "apply_debuff", "cleanse",
                    "break_terrain", "set_cooldown_or_flag", "ally_damage_share", "summon", "teleport_targets",
                    "launch_projectile",
                    // C 波 · S4 · C3：第 13 项（伤害重定向；前 12 项序数与 wire 名一字不动）
                    "damage_redirect",
                    // C 波 · S6（C6/C7）：第 14/15 项（脚下平台 / 多段跳；前 13 项序数与 wire 名一字不动）
                    "foot_platform", "air_jump"
                    // 片 4a-1R（尘裁决二 / B4）：第 16 项 execute 载荷退役（处决并入 damage 块属性）
                },
                SkillV2Enums.PayloadKindNames);
            Assert.Equal(15, Enum.GetValues(typeof(SkillPayloadKind)).Length);
        }

        [Fact]
        public void SpecialHandler_HasSixHooks_AndNoneIsEmptyWire()
        {
            // 模块组装化批 B5b：战斗 4 值（ally_damage_share / special_traversal / death_ward_seal /
            // orbit_weapon_volley）硬退役 ⇒ 真实钩子名 10 → 6、枚举 11 → 7（含 None）。
            Assert.Equal(
                new[] { "valheim_world_hook", "spawn_obstacle", "conjure_food", "foot_platform", "air_jump",
                    // D 波 · S1：制作工坊
                    "craft_workshop" },
                SkillV2Enums.SpecialHandlerNames);
            // 6 个钩子 + 空/none 表示无钩子
            Assert.Equal(7, Enum.GetValues(typeof(SkillSpecialHandler)).Length);
            Assert.Equal("", SkillV2Enums.ToWire(SkillSpecialHandler.None));
            // 退役批 R4b：CSV 22 行已真改清空 ⇒ 墓碑容忍表**必须恒为空**（任何值重新登记 = 又把容忍开回来了）
            // 反面台账（“这些值属于拒收，不是容忍”）在 SkillLegacyRejectRules.RetiredHandlerValues。
            Assert.Empty(SkillV2Enums.RetiredSpecialHandlerNames);
            // 退役值碰新词表仍是硬错（枚举解析失败）——拒收门/CSV 解析都靠这个前提
            foreach (string retired in SkillLegacyRejectRules.RetiredHandlerValues)
            {
                SkillSpecialHandler ignored;
                Assert.False(SkillV2Enums.TryParseSpecialHandler(retired, out ignored), retired);
            }
        }

        [Fact]
        public void PassiveTrigger_HasTenEventTriggersPlusNone()
        {
            // 15b：事件触发器扩三种（on_kill/on_block/on_dodge），7→10
            Assert.Equal(
                new[] { "none", "hp_below", "backstab", "on_hit", "on_hit_taken", "on_kill", "on_block", "on_dodge", "out_of_combat", "ally_aura", "true_body_active" },
                SkillV2Enums.PassiveTriggerNames);
            Assert.Equal(11, Enum.GetValues(typeof(PassiveTrigger)).Length);
            Assert.Equal(10, SkillV2Enums.PassiveTriggerNames.Count - 1);
        }

        [Fact]
        public void PassiveMode_HasFiveSpecModes()
        {
            Assert.Equal(
                new[] { "permanent", "conditional", "event", "aura", "true_body_link" },
                SkillV2Enums.PassiveModeNames);
            Assert.Equal(5, Enum.GetValues(typeof(PassiveMode)).Length);
        }

        [Fact]
        public void EveryEnumValue_RoundTripsThroughItsWireName()
        {
            foreach (var v in (SkillTargeting[])Enum.GetValues(typeof(SkillTargeting)))
            {
                SkillTargeting parsed;
                Assert.True(SkillV2Enums.TryParseTargeting(SkillV2Enums.ToWire(v), out parsed));
                Assert.Equal(v, parsed);
            }
            foreach (var v in (SkillDelivery[])Enum.GetValues(typeof(SkillDelivery)))
            {
                SkillDelivery parsed;
                Assert.True(SkillV2Enums.TryParseDelivery(SkillV2Enums.ToWire(v), out parsed));
                Assert.Equal(v, parsed);
            }
            foreach (var v in (SkillPayloadKind[])Enum.GetValues(typeof(SkillPayloadKind)))
            {
                SkillPayloadKind parsed;
                Assert.True(SkillV2Enums.TryParsePayloadKind(SkillV2Enums.ToWire(v), out parsed));
                Assert.Equal(v, parsed);
            }
            foreach (var v in (SkillSpecialHandler[])Enum.GetValues(typeof(SkillSpecialHandler)))
            {
                SkillSpecialHandler parsed;
                Assert.True(SkillV2Enums.TryParseSpecialHandler(SkillV2Enums.ToWire(v), out parsed));
                Assert.Equal(v, parsed);
            }
            foreach (var v in (PassiveMode[])Enum.GetValues(typeof(PassiveMode)))
            {
                PassiveMode parsed;
                Assert.True(SkillV2Enums.TryParsePassiveMode(SkillV2Enums.ToWire(v), out parsed));
                Assert.Equal(v, parsed);
            }
            foreach (var v in (PassiveTrigger[])Enum.GetValues(typeof(PassiveTrigger)))
            {
                PassiveTrigger parsed;
                Assert.True(SkillV2Enums.TryParsePassiveTrigger(SkillV2Enums.ToWire(v), out parsed));
                Assert.Equal(v, parsed);
            }
        }

        [Theory]
        [InlineData("")]
        [InlineData("Self")]
        [InlineData(" all ")]
        [InlineData("enemy-front-single")]
        [InlineData("enemy_all")]
        public void TryParseTargeting_RejectsUnknownOrMisspelledNames(string raw)
        {
            SkillTargeting parsed;
            Assert.False(SkillV2Enums.TryParseTargeting(raw, out parsed));
        }

        [Theory]
        [InlineData("channel")]
        [InlineData("channeling_hold")]
        [InlineData("burst")]
        public void TryParseDelivery_RejectsUnknownNames(string raw)
        {
            SkillDelivery parsed;
            Assert.False(SkillV2Enums.TryParseDelivery(raw, out parsed));
        }

        [Theory]
        [InlineData("debuff")]
        [InlineData("shield")]
        [InlineData("heal")]
        public void TryParsePayloadKind_RejectsUnknownNames(string raw)
        {
            SkillPayloadKind parsed;
            Assert.False(SkillV2Enums.TryParsePayloadKind(raw, out parsed));
        }

        [Theory]
        [InlineData("summon")]
        [InlineData("walk_on_water")]
        [InlineData("conjurefood")]
        public void TryParseSpecialHandler_RejectsUnknownHookNames(string raw)
        {
            SkillSpecialHandler parsed;
            Assert.False(SkillV2Enums.TryParseSpecialHandler(raw, out parsed));
        }

        [Theory]
        [InlineData("", SkillSpecialHandler.None)]
        [InlineData("   ", SkillSpecialHandler.None)]
        [InlineData("none", SkillSpecialHandler.None)]
        [InlineData("conjure_food", SkillSpecialHandler.ConjureFood)]
        public void TryParseSpecialHandler_TreatsEmptyAndNoneAsNoHook(string raw, SkillSpecialHandler expected)
        {
            SkillSpecialHandler parsed;
            Assert.True(SkillV2Enums.TryParseSpecialHandler(raw, out parsed));
            Assert.Equal(expected, parsed);
        }

        [Theory]
        [InlineData("mid_hp")]
        [InlineData("passive")]
        public void TryParsePassiveTrigger_RejectsUnknownNames(string raw)
        {
            PassiveTrigger parsed;
            Assert.False(SkillV2Enums.TryParsePassiveTrigger(raw, out parsed));
        }

        [Theory]
        [InlineData("permanent", PassiveTrigger.HpBelow, false)]
        [InlineData("permanent", PassiveTrigger.None, true)]
        [InlineData("conditional", PassiveTrigger.HpBelow, true)]
        [InlineData("conditional", PassiveTrigger.Backstab, true)]
        [InlineData("conditional", PassiveTrigger.OutOfCombat, true)]
        [InlineData("conditional", PassiveTrigger.OnHit, false)]
        [InlineData("conditional", PassiveTrigger.None, false)]
        [InlineData("event", PassiveTrigger.OnHit, true)]
        [InlineData("event", PassiveTrigger.OnHitTaken, true)]
        [InlineData("event", PassiveTrigger.HpBelow, false)]
        [InlineData("aura", PassiveTrigger.AllyAura, true)]
        [InlineData("aura", PassiveTrigger.OnHit, false)]
        [InlineData("true_body_link", PassiveTrigger.TrueBodyActive, true)]
        [InlineData("true_body_link", PassiveTrigger.None, false)]
        public void PassiveModeAndTrigger_AreValidatedAsAPartition(string modeWire, PassiveTrigger trigger, bool expectedAllowed)
        {
            PassiveMode mode;
            Assert.True(SkillV2Enums.TryParsePassiveMode(modeWire, out mode));
            Assert.Equal(expectedAllowed, SkillV2Enums.IsPassiveTriggerAllowed(mode, trigger));
        }

        // ---------- 参数语法 ----------

        [Fact]
        public void TryParseParamMap_ParsesSemicolonSeparatedKeyValuePairs()
        {
            SkillParamMap map;
            string error;
            Assert.True(SkillParamSyntax.TryParseParamMap("radius=6;angle=90", out map, out error), error);
            Assert.Equal(2, map.Count);
            Assert.Equal(6f, map.GetFloat("radius", -1f));
            Assert.Equal(90f, map.GetFloat("angle", -1f));
            Assert.False(map.Has("count"));
        }

        [Fact]
        public void TryParseParamMap_TreatsBlankAsEmpty()
        {
            SkillParamMap map;
            string error;
            Assert.True(SkillParamSyntax.TryParseParamMap("   ", out map, out error), error);
            Assert.True(map.IsEmpty);
            Assert.True(SkillParamMap.Empty.IsEmpty);
        }

        [Theory]
        [InlineData("radius", "缺少 = 号")]
        [InlineData("radius=", "键缺值")]
        [InlineData("=6", "值缺键")]
        [InlineData("radius=6;;angle=9", "空项")]
        [InlineData("radius=6 7", "值含空格")]
        [InlineData("radius=NaN", "NaN 不是合法数字")]
        [InlineData("Radius=6", "参数键必须小写标识符")]
        [InlineData("radius=6;radius=7", "重复键")]
        public void TryParseParamMap_RejectsMalformedPairs(string raw, string why)
        {
            SkillParamMap map;
            string error;
            Assert.False(SkillParamSyntax.TryParseParamMap(raw, out map, out error), "应当拒绝：" + why);
            Assert.False(string.IsNullOrEmpty(error));
        }
    }

    // 四张 |-CSV 的强类型行模型与解析器测试：列数、表头、枚举、参数、编码与换行
    public sealed class SkillCsvV2ParserTests
    {
        [Fact]
        public void ColumnHeaders_MatchTheSpecVerbatim()
        {
            Assert.Equal("wuhun_id|wuhun_category|wuhun_name|alias|two_handed|base_panel_mult|growth_mult|tint_rgb|form_kit|profile|tri_speed|tri_atkspd|tri_armor|weakness_profile",
                string.Join("|", SkillCsvV2Parser.WuhunColumns));
            Assert.Equal("skill_id|wuhun_id|slot|school|name_base|display_desc|template_ref|cd|spirit_cost|spirit_drain_per_sec|dmg_scale|targeting|target_params|delivery|delivery_params|payloads|special_handler",
                string.Join("|", SkillCsvV2Parser.ActiveColumns));
            Assert.Equal("skill_id|wuhun_id|slot|name_base|display_desc|mode|trigger|condition|scope_tag|effects|special_handler",
                string.Join("|", SkillCsvV2Parser.PassiveColumns));
            Assert.Equal("skill_id|anim_spec|effect_text|sound_key|volume|pitch|vfx_preset|vfx_color|vfx_scale",
                string.Join("|", SkillCsvV2Parser.PresentationColumns));

            // 旧列必须彻底退场
            Assert.DoesNotContain("grow_lv1", string.Join("|", SkillCsvV2Parser.ActiveColumns));
            Assert.DoesNotContain("grow_lv99", string.Join("|", SkillCsvV2Parser.ActiveColumns));
            Assert.DoesNotContain("name_prefix_priority", string.Join("|", SkillCsvV2Parser.PassiveColumns));
        }

        // ---------- 编码 / 换行 ----------

        [Fact]
        public void ValidateUtf8NoBomAndLf_AcceptsPlainLfUtf8()
        {
            byte[] raw = new UTF8Encoding(false).GetBytes("wuhun_id|wuhun_name\nW01|剑\n");
            Assert.Null(SkillCsvV2Parser.ValidateUtf8NoBomAndLf(raw, "wuhun.csv"));
        }

        [Fact]
        public void ValidateUtf8NoBomAndLf_RejectsUtf8Bom()
        {
            byte[] body = new UTF8Encoding(false).GetBytes("wuhun_id|wuhun_name\nW01|剑\n");
            var raw = new byte[body.Length + 3];
            raw[0] = 0xEF; raw[1] = 0xBB; raw[2] = 0xBF;
            Array.Copy(body, 0, raw, 3, body.Length);

            string error = SkillCsvV2Parser.ValidateUtf8NoBomAndLf(raw, "wuhun.csv");
            Assert.NotNull(error);
            Assert.Contains("BOM", error);
            Assert.Contains("wuhun.csv", error);
        }

        [Fact]
        public void ValidateUtf8NoBomAndLf_RejectsCrlfAndLoneCr()
        {
            Assert.NotNull(SkillCsvV2Parser.ValidateUtf8NoBomAndLf(Encoding.UTF8.GetBytes("a|b\r\nc|d\n"), "x.csv"));
            Assert.NotNull(SkillCsvV2Parser.ValidateUtf8NoBomAndLf(Encoding.UTF8.GetBytes("a|b\rc|d\n"), "x.csv"));
        }

        [Fact]
        public void ValidateUtf8NoBomAndLf_RejectsInvalidUtf8Bytes()
        {
            Assert.NotNull(SkillCsvV2Parser.ValidateUtf8NoBomAndLf(new byte[] { 0x61, 0xFF, 0x0A }, "x.csv"));
        }

        [Fact]
        public void TryDecodeUtf8_ReturnsTextForCleanInput_AndErrorOtherwise()
        {
            string text;
            string error;
            Assert.True(SkillCsvV2Parser.TryDecodeUtf8(new UTF8Encoding(false).GetBytes("a|b\n"), "x.csv", out text, out error), error);
            Assert.Equal("a|b\n", text);
            Assert.False(SkillCsvV2Parser.TryDecodeUtf8(new byte[] { 0x61, 0xFF }, "x.csv", out text, out error));
            Assert.NotNull(error);
        }

        // ---------- wuhun.csv ----------

        [Fact]
        public void ParseWuhunCsv_ReadsAllNineColumnsOf56Souls()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseWuhunCsv(SkillV2Fixture.WuhunCsv(), "wuhun.csv", errors);
            Assert.Empty(errors);
            Assert.Equal(56, rows.Count);
            Assert.Contains(rows, r => r.WuhunId == "W22");
            Assert.DoesNotContain(rows, r => r.WuhunId == "W09");

            var w19 = rows.Find(r => r.WuhunId == "W19");
            Assert.Equal("weapon", w19.Category);
            Assert.True(w19.TwoHanded);
            Assert.Equal(1.35f, w19.BasePanelMult);
            Assert.Equal(1.25f, w19.GrowthMult);
            // 器武魂不参与附体形态，但 truebody-glow 波起有自己的个性色（真身武器光膜色），form_kit 仍必须为空
            Assert.Equal("#6FB8E6", w19.TintRgb);
            Assert.Equal("", w19.FormKit);

            var w22 = rows.Find(r => r.WuhunId == "W22");
            Assert.Equal("灵肴鼎", w22.Name);
            Assert.False(w22.TwoHanded);
            Assert.Equal("#FFB37F", w22.TintRgb);
            Assert.Equal("", w22.FormKit);

            // 兽武魂与 Boss 魂的 tint_rgb/form_kit 按无损金表填充（与 BeastFormRules.TintFor 等价）
            var b01 = rows.Find(r => r.WuhunId == "B01");
            Assert.Equal("#F28C73", b01.TintRgb);
            Assert.Equal("canine", b01.FormKit);
            var b05 = rows.Find(r => r.WuhunId == "B05");
            Assert.Equal("#8CD9FF", b05.TintRgb);
            Assert.Equal("drake_whelp", b05.FormKit);
            var s01 = rows.Find(r => r.WuhunId == "S01");
            Assert.Equal("#FF5952", s01.TintRgb);
            Assert.Equal("boss_stag", s01.FormKit);
        }

        [Fact]
        public void ParseWuhunCsv_RejectsWrongColumnCount()
        {
            var errors = new List<string>();
            string csv = SkillV2Fixture.WuhunHeader + "\nW01|weapon|剑||0|1.00\n";
            var rows = SkillCsvV2Parser.ParseWuhunCsv(csv, "wuhun.csv", errors);
            Assert.Empty(rows);
            Assert.Contains(errors, e => e.Contains("列"));
        }

        [Fact]
        public void ParseWuhunCsv_RejectsWrongHeaderAndLegacyCommaLayout()
        {
            var errors = new List<string>();
            SkillCsvV2Parser.ParseWuhunCsv("wuhun_id,wuhun_category,wuhun_name\nW01,weapon,剑\n", "wuhun.csv", errors);
            Assert.NotEmpty(errors);
            Assert.Contains(errors, e => e.Contains("表头"));
        }

        // ---------- active_skill_defs.csv ----------

        [Fact]
        public void ParseActiveCsv_ReadsAllSeventeenColumns()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(SkillV2Fixture.ActiveCsv(), "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            Assert.Equal(505, rows.Count);

            var row = rows.Find(r => r.SkillId == "W01_A01");
            Assert.NotNull(row);
            Assert.Equal("W01", row.WuhunId);
            Assert.Equal(1, row.Slot);
            Assert.Equal("强攻", row.School);
            Assert.False(string.IsNullOrEmpty(row.TemplateRef));
            Assert.Equal(SkillTargeting.Self, row.Targeting);
            Assert.True(row.TargetParams.IsEmpty);
            Assert.Equal(SkillDelivery.Instant, row.Delivery);
            // 退役批 R4b：W01_A01 的 special_handler 现在是**真的空**（原 orbit_weapon_volley 已随 CSV 真改清空）
            Assert.Equal(SkillSpecialHandler.None, row.SpecialHandler);
            Assert.Single(row.Payloads);
            Assert.Equal(SkillPayloadKind.Damage, row.Payloads[0].Kind);

            var channel = rows.Find(r => r.Delivery == SkillDelivery.ChannelHold);
            Assert.NotNull(channel);
            Assert.True(channel.SpiritDrainPerSec > 0f);

            var share = rows.Find(r => r.SkillId == "W18_A05");
            Assert.NotNull(share);
            // 同上：`ally_damage_share` 钩子已不在 CSV 里，但**载荷 kind 仍是 ally_damage_share**
            Assert.Equal(SkillSpecialHandler.None, share.SpecialHandler);
            Assert.Contains(share.Payloads, p => p.Kind == SkillPayloadKind.AllyDamageShare);
        }

        [Fact]
        public void ParseActiveCsv_RejectsUnknownEnums()
        {
            AssertActiveRowRejected("W01_A01", 11, "enemy_all", "targeting");
            AssertActiveRowRejected("W01_A01", 13, "burst", "delivery");
            AssertActiveRowRejected("W01_A01", 16, "summon", "special_handler");
            AssertActiveRowRejected("W01_A01", 15, "damage;heal", "payload");
        }

        [Fact]
        public void ParseActiveCsv_RejectsMalformedParams()
        {
            AssertActiveRowRejected("W01_A01", 12, "raduis=6", "target_params");
            AssertActiveRowRejected("W01_A01", 14, "count=3", "delivery_params");
            AssertActiveRowRejected("W01_A01", 15, "dot", "duration");
        }

        [Fact]
        public void ParseActiveCsv_RejectsWrongColumnCount()
        {
            string header = SkillV2Fixture.ActiveHeader;
            var errors = new List<string>();
            // 16 列（少一列）
            SkillCsvV2Parser.ParseActiveCsv(header + "\nW01_A01|W01|1|强攻|名|述|tpl|10|20|0|1.2|self||instant||damage\n", "active_skill_defs.csv", errors);
            Assert.NotEmpty(errors);

            // 18 列（旧表 grow_lv1 等列偷偷回来）
            errors.Clear();
            string legacy = SkillV2Fixture.SetActiveColumn(SkillV2Fixture.ActiveRow("W01_A01"), 7, "10") + "|extra";
            SkillCsvV2Parser.ParseActiveCsv(header + "\n" + legacy + "\n", "active_skill_defs.csv", errors);
            Assert.NotEmpty(errors);
            Assert.Contains(errors, e => e.Contains("列"));
        }

        // ---------- passive_skill_defs.csv ----------

        [Fact]
        public void ParsePassiveCsv_ReadsAllElevenColumns()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePassiveCsv(SkillV2Fixture.PassiveCsv(), "passive_skill_defs.csv", errors);
            Assert.Empty(errors);
            Assert.Equal(504, rows.Count);

            var body = rows.Find(r => r.SkillId == "S01_P09");
            Assert.NotNull(body);
            Assert.Equal(PassiveMode.TrueBodyLink, body.Mode);
            Assert.Equal(PassiveTrigger.TrueBodyActive, body.Trigger);
            Assert.True(body.Effects.Has("damage_pct"));

            var hp = rows.Find(r => r.Trigger == PassiveTrigger.HpBelow);
            Assert.NotNull(hp);
            Assert.Equal(PassiveMode.Conditional, hp.Mode);
            Assert.Equal(40f, hp.Condition.GetFloat("hp_pct", -1f));
        }

        [Fact]
        public void ParsePassiveCsv_RejectsUnknownEnumsAndModeTriggerMismatch()
        {
            AssertPassiveRowRejected("W01_P01", 6, "mid_hp", "trigger");
            AssertPassiveRowRejected("W01_P01", 5, "always", "mode");
            AssertPassiveRowRejected("W01_P01", 6, "hp_below", "trigger");
            AssertPassiveRowRejected("W01_P03", 7, "", "hp_pct");
            AssertPassiveRowRejected("W01_P01", 9, "spirit_regen=0", "effects");
            AssertPassiveRowRejected("W01_P01", 9, "spirit_regenn=5", "effects");
        }

        // ---------- skill_presentation.csv ----------

        [Fact]
        public void ParsePresentationCsv_ReadsAllNineColumns()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePresentationCsv(SkillV2Fixture.PresentationCsv(), "skill_presentation.csv", errors);
            Assert.Empty(errors);
            Assert.Equal(1009, rows.Count);

            var row = rows.Find(r => r.SkillId == "W01_A01");
            Assert.NotNull(row);
            Assert.Equal("sfx_sword_hit", row.SoundKey);
            Assert.Equal(1f, row.Volume);
            Assert.Equal(1f, row.Pitch);
            Assert.Equal(1f, row.VfxScale);
            Assert.Equal("#FFAA22", row.VfxColor);
        }

        [Fact]
        public void ParsePresentationCsv_RejectsNonNumericColumns()
        {
            var errors = new List<string>();
            string csv = SkillV2Fixture.PresentationHeader + "\nW01_A01|swing|desc|sfx_a|abc|1|vfx|#FFFFFF|1\n";
            SkillCsvV2Parser.ParsePresentationCsv(csv, "skill_presentation.csv", errors);
            Assert.NotEmpty(errors);
            Assert.Contains(errors, e => e.Contains("volume"));
        }

        // ---------- 辅助 ----------

        private static void AssertActiveRowRejected(string skillId, int columnIndex, string newValue, string expectedHint)
        {
            var errors = new List<string>();
            string row = SkillV2Fixture.SetActiveColumn(SkillV2Fixture.ActiveRow(skillId), columnIndex, newValue);
            var rows = SkillCsvV2Parser.ParseActiveCsv(SkillV2Fixture.ActiveHeader + "\n" + row + "\n", "active_skill_defs.csv", errors);
            Assert.Empty(rows);
            Assert.Contains(errors, e => e.IndexOf(expectedHint, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static void AssertPassiveRowRejected(string skillId, int columnIndex, string newValue, string expectedHint)
        {
            var errors = new List<string>();
            string row = SkillV2Fixture.SetActiveColumn(SkillV2Fixture.PassiveRow(skillId), columnIndex, newValue);
            var rows = SkillCsvV2Parser.ParsePassiveCsv(SkillV2Fixture.PassiveHeader + "\n" + row + "\n", "passive_skill_defs.csv", errors);
            Assert.Empty(rows);
            Assert.Contains(errors, e => e.IndexOf(expectedHint, StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }

    // 最小合法全量 fixture：56 武魂 × 9 主动 + 9 被动 + 1009 表现（W22 灵肴鼎扩池第 10 主动槽）
    internal static class SkillV2Fixture
    {
        public static readonly string[] WeaponIds = BuildWeaponIds();
        public static readonly string[] BeastIds = BuildBeastIds();
        public static readonly string[] BossIds = BuildBossIds();

        public static readonly string[] SoundKeys = { "sfx_sword_hit", "file:sword_wave.wav" };

        public static string WuhunHeader { get { return string.Join("|", SkillCsvV2Parser.WuhunColumns); } }
        public static string ActiveHeader { get { return string.Join("|", SkillCsvV2Parser.ActiveColumns); } }
        public static string PassiveHeader { get { return string.Join("|", SkillCsvV2Parser.PassiveColumns); } }
        public static string PresentationHeader { get { return string.Join("|", SkillCsvV2Parser.PresentationColumns); } }

        private static readonly string[] s_targetingWire =
        {
            "self", "allies_radius", "enemy_front_single", "enemy_cone",
            "enemy_circle_self", "enemy_circle_point", "enemy_line", "world_terrain"
        };

        private static readonly string[] s_targetParams =
        {
            "", "radius=8", "range=6", "angle=90",
            "radius=5", "radius=4;range=12", "length=10;width=1.5", "radius=3"
        };

        private static readonly string[] s_deliveryWire =
        {
            "instant", "instant", "projectile", "chain_jump",
            "dash_move", "persistent_zone", "channel_hold", "reactive_window"
        };

        private static readonly string[] s_deliveryParams =
        {
            "", "", "speed=25", "count=4",
            "distance=6", "duration=6", "duration=2.5", "window=1.2"
        };

        private static string[] BuildWeaponIds()
        {
            var list = new List<string>();
            for (int i = 1; i <= 8; i++) list.Add("W" + i.ToString("00"));
            for (int i = 10; i <= 13; i++) list.Add("W" + i.ToString("00"));
            for (int i = 15; i <= 22; i++) list.Add("W" + i.ToString("00"));
            return list.ToArray();
        }

        private static string[] BuildBeastIds()
        {
            var list = new List<string>();
            for (int i = 1; i <= 28; i++) list.Add("B" + i.ToString("00"));
            return list.ToArray();
        }

        private static string[] BuildBossIds()
        {
            var list = new List<string>();
            for (int i = 1; i <= 8; i++) list.Add("S" + i.ToString("00"));
            return list.ToArray();
        }

        public static IEnumerable<string> AllWuhunIds()
        {
            foreach (var id in WeaponIds) yield return id;
            foreach (var id in BeastIds) yield return id;
            foreach (var id in BossIds) yield return id;
        }

        public static int WuhunCount { get { return WeaponIds.Length + BeastIds.Length + BossIds.Length; } }

        // ---------------- wuhun.csv ----------------

        public static string[] WuhunRows()
        {
            var rows = new List<string>();
            foreach (var id in WeaponIds) rows.Add(WuhunRow(id, "weapon"));
            foreach (var id in BeastIds) rows.Add(WuhunRow(id, "beast"));
            foreach (var id in BossIds) rows.Add(WuhunRow(id, "boss"));
            return rows.ToArray();
        }

        // M4-02 切片 A1 / truebody-glow 波：全 56 行的 tint_rgb 金表（与 data/wuhun.csv 逐字一致，
        // 数值完全等价 BeastFormRules.TintFor 的 24-bit 打包）；form_kit 仍只有 beast/boss 有值，器武魂留空。
        private static readonly string[] s_wuhunTintKit = new[]
        {
            "W01|#7FD4FF|", "W02|#FF9A3D|", "W03|#FFC94D|", "W04|#C0D8FF|", "W05|#9FB8FF|",
            "W06|#AEEFC4|", "W07|#A8E6A1|", "W08|#D9C07F|", "W10|#C79BFF|", "W11|#B8C4D9|",
            "W12|#A9B8C9|", "W13|#9AA9BA|", "W15|#D98E4A|", "W16|#FFD98C|", "W17|#8FD97F|",
            "W18|#7FA8FF|", "W19|#6FB8E6|", "W20|#E5822B|", "W21|#E0A93A|", "W22|#FFB37F|",
            "B01|#F28C73|canine", "B02|#F28C73|ursine", "B03|#F28C73|boar",
            "B04|#F28C73|cervid", "B05|#8CD9FF|drake_whelp", "B06|#80FF80|serpent",
            "B07|#CCB89E|bovine", "B08|#CCB89E|brute_moss", "B09|#F28C73|sylvan_bark",
            "B10|#F28C73|undead_skull", "B11|#CCB89E|rock", "B12|#F28C73|insect_sting",
            "B13|#F28C73|winged_bat", "B14|#8CD9FF|spectral", "B15|#80FF80|ooze",
            "B16|#F28C73|insect_arachnid", "B17|#8CD9FF|brute_frost", "B18|#F28C73|canine_mane",
            "B19|#FF8C40|boar_ash", "B20|#80FF80|insect_queen", "B21|#F28C73|insect_small",
            "B22|#F28C73|dvergr", "B23|#80FF80|serpent_bone", "B24|#8CD9FF|brute_frost_elaking",
            "B25|#FF8C40|ursine_undead", "B26|#FF8C40|avian", "B27|#CCB89E|rock_bark",
            "B28|#FF8C40|undead_charred",
            "S01|#FF5952|boss_stag", "S02|#8CD973|boss_tree", "S03|#73F28C|boss_ooze",
            "S04|#99D9FF|boss_drake_frost", "S05|#FF9933|boss_king", "S06|#8CFFD9|boss_queen",
            "S07|#73BFFF|boss_drake_fire", "S08|#D9EBFF|boss_jotun"
        };

        private static string[] WuhunTintAndKit(string id)
        {
            for (int i = 0; i < s_wuhunTintKit.Length; i++)
            {
                string[] p = s_wuhunTintKit[i].Split('|');
                if (p[0] == id) return new[] { p[1], p[2] };
            }
            return new[] { "", "" };
        }

        // M5-01 切片 1b：beast/boss 的 profile/tri_speed/tri_atkspd/tri_armor/weakness_profile 金表
        //（与 data/wuhun.csv §P1-final 逐字一致，复用 recon §A.5；器武魂五列留空）。
        private static readonly string[] s_wuhunProfile = new[]
        {
            "B01|敏攻|高|高|低|敏攻", "B02|坦克|低|低|高|坦克", "B03|敏攻冲锋|高|中|中|敏攻",
            "B04|特殊机动|高|低|低|特殊", "B05|法伤AOE|中|中|中|飞行", "B06|毒虫|中|中|低|毒虫",
            "B07|坦克|低|低|高|坦克", "B08|坦克|低|低|高|坦克", "B09|法伤|中|中|低|法伤",
            "B10|敏攻|中|中|中|敏攻", "B11|坦克|低|低|高|坦克", "B12|敏攻|高|高|低|敏攻",
            "B13|特殊飞行|高|中|低|飞行", "B14|法伤|中|中|低|法伤", "B15|毒虫|低|低|中|毒虫",
            "B16|敏攻穿刺|高|高|低|敏攻", "B17|坦克|低|低|高|坦克", "B18|敏攻|高|高|低|敏攻",
            "B19|火冲锋|高|中|中|敏攻", "B20|坦克|低|低|中|毒虫", "B21|毒虫|中|高|低|毒虫",
            "B22|法伤|中|中|中|法伤", "B23|毒虫|中|中|中|毒虫", "B24|坦克|低|低|高|坦克",
            "B25|坦克|中|低|高|坦克", "B26|特殊飞行|高|中|低|飞行", "B27|坦克|低|低|高|坦克",
            "B28|坦克|中|低|高|坦克",
            "S01|Boss敏攻|高|高|中|敏攻", "S02|Boss坦克|低|低|高|坦克", "S03|Boss坦克|低|低|高|坦克",
            "S04|Boss飞行|中|中|中|飞行", "S05|Boss法伤|中|中|中|法伤", "S06|Boss敏攻穿刺|中|中|中|敏攻",
            "S07|Boss法伤|中|中|中|法伤", "S08|Boss坦克|低|低|高|坦克"
        };

        private static string[] WuhunProfile(string id)
        {
            for (int i = 0; i < s_wuhunProfile.Length; i++)
            {
                string[] p = s_wuhunProfile[i].Split('|');
                if (p[0] == id) return new[] { p[1], p[2], p[3], p[4], p[5] };
            }
            return new[] { "", "", "", "", "" };
        }

        private static string WuhunRow(string id, string category)
        {
            bool twoHanded = id == "W19" || id == "W20" || id == "W21";
            string baseMult = twoHanded ? "1.35" : "1.00";
            string growth = twoHanded ? "1.25" : "1.00";
            string name = id == "W22" ? "灵肴鼎" : (id + "武魂");
            string alias = id == "W22" ? "食物系器武魂" : "";
            string[] tintKit = WuhunTintAndKit(id);
            string[] profile = WuhunProfile(id);
            return string.Join("|", new[]
            {
                id, category, name, alias, twoHanded ? "1" : "0", baseMult, growth, tintKit[0], tintKit[1],
                profile[0], profile[1], profile[2], profile[3], profile[4]
            });
        }

        public static string WuhunCsv()
        {
            return Build(WuhunHeader, WuhunRows());
        }

        // ---------------- active_skill_defs.csv ----------------

        public static string[] ActiveRows()
        {
            var rows = new List<string>();
            foreach (var wid in AllWuhunIds())
            {
                for (int slot = 1; slot <= 9; slot++)
                {
                    rows.Add(ActiveRow(wid, slot));
                }
                // W22 灵肴鼎扩池：额外第 10 主动槽（生命链接），其余 55 武魂仍 1~9
                if (wid == "W22") rows.Add(ActiveRow(wid, 10));
            }
            return rows.ToArray();
        }

        public static string ActiveRow(string skillId)
        {
            foreach (var row in ActiveRows())
            {
                if (row.StartsWith(skillId + "|", StringComparison.Ordinal)) return row;
            }
            throw new InvalidOperationException("no active row: " + skillId);
        }

        private static string ActiveRow(string wid, int slot)
        {
            int idx = (slot - 1) % 8;
            string skillId = wid + "_A" + slot.ToString("00");
            string targeting = s_targetingWire[idx];
            string targetParams = s_targetParams[idx];
            string delivery = s_deliveryWire[idx];
            string deliveryParams = s_deliveryParams[idx];
            string payloads = slot % 3 == 1 ? "damage:scale=1.0"
                : slot % 3 == 2 ? "damage:scale=1.0;dot:duration=3"
                : "damage:scale=1.0;heal_resource:resource=hp,amount=40";
            string handler = "";
            string dmgScale = DmgForSlot(slot);

            // 退役批 R4b：墓碑容忍已摘空 + 真数据 22 行已改清空 ⇒ 夹具不再写退役 handler 值（否则就是造非法行）
            if (skillId == "B10_A09") handler = "spawn_obstacle";
            if (wid == "W22" && slot <= 3) handler = "conjure_food";
            if (skillId == "W18_A05")
            {
                targeting = "allies_radius";
                targetParams = "radius=8";
                delivery = "instant";
                deliveryParams = "";
                payloads = "ally_damage_share:ratio=0.35,radius=8";
                dmgScale = "0"; // 纯分摊辅助技，不承担伤害倍率
            }

            float drain = delivery == "channel_hold" ? 10f : 0f; // ADR-0007 引导技每秒耗魂 8-12
            return string.Join("|", new[]
            {
                skillId,
                wid,
                slot.ToString(),
                "强攻",
                wid + "主动" + slot.ToString(),
                wid + " 第 " + slot.ToString() + " 槽主动技",
                "tpl_active_" + idx.ToString(),
                CdForSlot(slot),
                SpiritForSlot(slot),
                drain.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
                dmgScale,
                targeting,
                targetParams,
                delivery,
                deliveryParams,
                payloads,
                handler
            });
        }

        // 每槽的 ADR-0007 档位：1/2 → 1 档，3/4 → 2 档，5/6/8 → 3 档，7 → 引导 4 档，9 → 2 档。
        // 夹具故意让「大招（3 档）」出现在 8 槽（7~9 槽区间），证明档位不再按槽号硬绑定。
        public static int TierForSlot(int slot)
        {
            if (slot <= 2) return 1;
            if (slot <= 4) return 2;
            if (slot == 5 || slot == 6 || slot == 8) return 3;
            if (slot == 7) return 4; // 该槽的 delivery 是 channel_hold
            return 2;
        }

        public static string CdForSlot(int slot)
        {
            switch (TierForSlot(slot))
            {
                case 1: return "7";
                case 2: return "13";
                case 3: return "25";
                default: return "22";
            }
        }

        public static string SpiritForSlot(int slot)
        {
            switch (TierForSlot(slot))
            {
                case 1: return "12";
                case 2: return "22";
                case 3: return "40";
                default: return "12";
            }
        }

        public static string DmgForSlot(int slot)
        {
            switch (TierForSlot(slot))
            {
                case 1: return "1.4";
                case 2: return "2.2";
                case 3: return "3.2";
                default: return "1.0";
            }
        }

        public static string ActiveCsv()
        {
            return Build(ActiveHeader, ActiveRows());
        }

        // ---------------- passive_skill_defs.csv ----------------

        public static string[] PassiveRows()
        {
            var rows = new List<string>();
            foreach (var wid in AllWuhunIds())
            {
                for (int slot = 1; slot <= 9; slot++) rows.Add(PassiveRow(wid, slot));
            }
            return rows.ToArray();
        }

        public static string PassiveRow(string skillId)
        {
            foreach (var row in PassiveRows())
            {
                if (row.StartsWith(skillId + "|", StringComparison.Ordinal)) return row;
            }
            throw new InvalidOperationException("no passive row: " + skillId);
        }

        private static string PassiveRow(string wid, int slot)
        {
            string skillId = wid + "_P" + slot.ToString("00");
            string mode;
            string trigger;
            string condition;
            string effects;
            // 被动入池波 S1：原先的 "strike" 不在 PassiveScopeTags 18 词内（运行时永不匹配的死标签），
            // 随四表校验口径收紧到 18 词而改成真实存在的 "blunt"（打击/钝击）。夹具语义不变。
            string scopeTag = slot == 5 ? "blunt" : "";
            string handler = "";

            if (slot <= 2)
            {
                mode = "permanent"; trigger = "none"; condition = ""; effects = "attack_speed_pct=5";
            }
            else if (slot == 3)
            {
                mode = "conditional"; trigger = "hp_below"; condition = "hp_pct=40"; effects = "damage_pct=8";
            }
            else if (slot == 4)
            {
                mode = "conditional"; trigger = "backstab"; condition = ""; effects = "crit_chance_pct=6";
            }
            else if (slot == 5)
            {
                mode = "event"; trigger = "on_hit"; condition = ""; effects = "spirit_regen=3";
            }
            else if (slot == 6)
            {
                mode = "event"; trigger = "on_hit_taken"; condition = ""; effects = "block_value=4";
            }
            else if (wid == "W22")
            {
                // W22 灵肴鼎第 7~9 槽专注团队辅助，不配战斗型真身联动
                mode = "aura"; trigger = "ally_aura"; condition = "radius=12"; effects = "hp_regen=2";
            }
            else
            {
                mode = "true_body_link"; trigger = "true_body_active"; condition = ""; effects = "damage_pct=6";
            }

            if (wid == "W22" && slot <= 2) handler = "conjure_food";

            return string.Join("|", new[]
            {
                skillId,
                wid,
                slot.ToString(),
                wid + "被动" + slot.ToString(),
                wid + " 第 " + slot.ToString() + " 槽被动技",
                mode,
                trigger,
                condition,
                scopeTag,
                effects,
                handler
            });
        }

        public static string PassiveCsv()
        {
            return Build(PassiveHeader, PassiveRows());
        }

        // ---------------- skill_presentation.csv ----------------

        public static string[] PresentationRows()
        {
            var rows = new List<string>();
            int i = 0;
            foreach (var wid in AllWuhunIds())
            {
                for (int slot = 1; slot <= 9; slot++)
                {
                    rows.Add(PresentationRow(wid + "_A" + slot.ToString("00"), i++));
                    rows.Add(PresentationRow(wid + "_P" + slot.ToString("00"), i++));
                }
                // W22 灵肴鼎扩池：第 10 主动槽的表现行
                if (wid == "W22") rows.Add(PresentationRow("W22_A10", i++));
            }
            return rows.ToArray();
        }

        public static string PresentationRow(string skillId)
        {
            int i = 0;
            foreach (var row in PresentationRows())
            {
                if (row.StartsWith(skillId + "|", StringComparison.Ordinal)) return row;
                i++;
            }
            throw new InvalidOperationException("no presentation row: " + skillId);
        }

        private static string PresentationRow(string skillId, int index)
        {
            string sound = SoundKeys[index % SoundKeys.Length];
            return string.Join("|", new[]
            {
                skillId,
                "swing_longsword0",
                "效果说明 " + skillId,
                sound,
                "1",
                "1",
                "vfx_slash",
                "#FFAA22",
                "1.0"
            });
        }

        public static string PresentationCsv()
        {
            return Build(PresentationHeader, PresentationRows());
        }

        /// <summary>与默认表现表一一对应的 .wav 物理文件名集合（已归一化）。</summary>
        public static HashSet<string> WavKeys()
        {
            return new HashSet<string>(StringComparer.Ordinal)
            {
                "sfx_sword_hit.wav",
                "sword_wave.wav"
            };
        }

        // ---------------- 单元格改写工具 ----------------

        public static string SetActiveColumn(string row, int columnIndex, string newValue)
        {
            var cols = row.Split('|');
            cols[columnIndex] = newValue;
            return string.Join("|", cols);
        }

        private static string Build(string header, string[] rows)
        {
            var sb = new StringBuilder();
            sb.Append(header).Append('\n');
            for (int i = 0; i < rows.Length; i++) sb.Append(rows[i]).Append('\n');
            return sb.ToString();
        }
    }
}
