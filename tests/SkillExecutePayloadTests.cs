using System;
using System.Collections.Generic;
using System.Globalization;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4a-1R（尘裁决二 / 规格 §15）：**处决并入 damage 块属性** —— `damage.execute=1` + `hp_threshold`
    /// + `scale`（处决倍率）三件套，独立 execute 块与 v3 的 execute 载荷 kind 全退役。
    ///
    /// 锁面（B4/B5/B8）：
    ///  ① v3 语法面退役：payload kind / wire 名 / per-kind 白名单 / 全局键表都不再有 execute 载荷，
    ///     `hp_threshold` / `multiplier` 也不再是 v3 payload 键（出料由适配器剥键，B3）；
    ///  ② 迁移面：finisher_window.enabled ⇒ damage 块挂上 execute=1 + hp_threshold，scale := multiplier；
    ///     原地没有 damage 块 ⇒ 新建 marker 块（timing 显式 on_cast，type slash，B7）；
    ///  ③ 写侧形状锁（B5/B8，走 TryMigrateLibrary 的「校验后提交」面做真负控）：
    ///     execute 块种类禁回潮 / 属性只许挂 damage / execute∈{0,1} / execute=0 禁带 hp /
    ///     hp∈(0,0.3] / scale（处决倍率）∈[0.5,3.0] / 至多 1 个 execute=1 damage 块。
    ///   运行期即死语义仍走 SkillFinisherRules 单源（禁第二份血量公式，见 SkillFinisherExecuteTests）。
    /// </summary>
    public sealed class SkillDamageExecuteAttributeTests
    {
        // ---------------------------------------------------------------- ① v3 语法面退役

        [Fact]
        public void V3PayloadKind_Execute_IsRetired()
        {
            SkillPayloadKind parsed;
            Assert.False(SkillV2Enums.TryParsePayloadKind("execute", out parsed));
            Assert.Equal(15, SkillV2Enums.PayloadKindNames.Count);
            Assert.Equal(15, Enum.GetValues(typeof(SkillPayloadKind)).Length);
            for (int i = 0; i < SkillV2Enums.PayloadKindNames.Count; i++)
            {
                Assert.NotEqual("execute", SkillV2Enums.PayloadKindNames[i]);
            }
            // 前 15 项序数不动（只砍掉尾部第 16 项）
            Assert.Equal(14, (int)SkillPayloadKind.AirJump);
        }

        [Fact]
        public void V3DamageWhitelist_DoesNotGainExecuteKeys()
        {
            // B3：v3 damage 白名单保持现状 —— 这两个键是**适配器出料前剥掉**的，不是 v3 语法新键
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Damage, "execute"));
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Damage, "hp_threshold"));
            Assert.DoesNotContain("hp_threshold", SkillParamRules.PayloadParamKeys);
            Assert.DoesNotContain("multiplier", SkillParamRules.PayloadParamKeys);

            var prms = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "scale", "1" }, { "type", "slash" }, { "execute", "1" }
            };
            string error;
            Assert.False(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(SkillPayloadKind.Damage, SkillParamMap.FromDictionary(prms, ""), ""), out error));
            Assert.Contains("execute", error);
        }

        // ---------------------------------------------------------------- ② 迁移面

        [Fact]
        public void Migrate_FinisherWindow_MergesIntoExistingDamageBlock()
        {
            ForgeJsonValue v4 = MigrateOk(Slim("CUST_EXEC_MERGE",
                "[{\"kind\":\"damage\",\"params\":{\"scale\":\"1\",\"type\":\"slash\"}}]",
                "{\"enabled\":true,\"execute\":true,\"trigger\":\"low_hp\",\"hp_threshold\":0.2,\"multiplier\":2.5}"));

            Assert.False(v4.Has("finisher_window"));
            ForgeJsonValue blocks = v4.Member("payloads");
            ForgeJsonValue prms = Assert.Single(blocks.Items).Member("params");
            Assert.Equal("damage", blocks.Items[0].StringOr("kind", ""));
            Assert.Equal("1", prms.StringOr("execute", ""));
            Assert.Equal(0.2, prms.NumberOr("hp_threshold", -1), 3);
            Assert.Equal(2.5, prms.NumberOr("scale", -1), 3);   // multiplier 披 scale 外衣（逐行保值，禁归一）
            // 旧键禁回潮：块里不再有 multiplier / trigger / cost
            Assert.False(prms.Has("multiplier"));
            Assert.False(prms.Has("trigger"));
            Assert.False(prms.Has("cost"));
        }

        [Fact]
        public void Migrate_FinisherWindow_WithoutDamageBlock_CreatesMarkerWithOnCastTiming()
        {
            // B7：marker 块 timing 显式 on_cast（zone 行也不会被 per_tick 分派误标）
            ForgeJsonValue v4 = MigrateOk(SlimZone("CUST_EXEC_MARKER", "[]",
                "{\"enabled\":true,\"execute\":true,\"trigger\":\"low_hp\",\"hp_threshold\":0.3,\"multiplier\":2}"));

            ForgeJsonValue blocks = v4.Member("payloads");
            ForgeJsonValue marker = Assert.Single(blocks.Items);
            Assert.Equal("damage", marker.StringOr("kind", ""));
            Assert.Equal("on_cast", marker.StringOr("timing", ""));
            ForgeJsonValue prms = marker.Member("params");
            Assert.Equal("1", prms.StringOr("execute", ""));
            Assert.Equal(0.3, prms.NumberOr("hp_threshold", -1), 3);
            Assert.Equal(2, prms.NumberOr("scale", -1), 3);
            Assert.Equal("slash", prms.StringOr("type", ""));
        }

        /// <summary>随包库抽查（golden 之外的单行探针）：W05_A02b 的无值中性化出料 + 窗口倍率保值。</summary>
        [Fact]
        public void Adapted_W05A02b_DamageBlockIsNeutral_AndWindowCarriesMultiplier()
        {
            string text = new System.Text.UTF8Encoding(false).GetString(
                System.IO.File.ReadAllBytes(System.IO.Path.Combine(RepoRoot(),
                    ForgeSkillMigrator.StagedRelativePath.Replace('/', System.IO.Path.DirectorySeparatorChar))));
            List<SkillDefV3> defs;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptLibrary(text, out defs, out error), error);
            SkillDefV3 def = null;
            foreach (SkillDefV3 d in defs) if (string.Equals(d.SkillId, "W05_A02b", StringComparison.Ordinal)) def = d;
            Assert.NotNull(def);
            Assert.NotNull(def.FinisherWindow);
            Assert.True(def.FinisherWindow.Execute);
            // 标准分批 b（2026-12-10）调值：multiplier 2 → 1.5
            Assert.Equal(1.5f, def.FinisherWindow.Multiplier, 3);
            bool sawDamage = false;
            foreach (SkillDefPayloadV3 p in def.Payloads)
            {
                if (p.Kind != SkillPayloadKind.Damage) continue;
                sawDamage = true;
                Assert.Equal("1", p.Params["scale"]);
                Assert.False(p.Params.ContainsKey("execute"));
                Assert.False(p.Params.ContainsKey("hp_threshold"));
            }
            Assert.True(sawDamage, "W05_A02b 应有 damage 块");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
        }

        // ---------------------------------------------------------------- ③ 写侧形状锁（负控）

        [Fact]
        public void ShapeLock_ExecuteKindBlock_IsRejected()
        {
            string error = MigrateErr(Slim("CUST_EXEC_BLOCK",
                "[{\"kind\":\"execute\",\"params\":{\"hp_threshold\":\"0.3\",\"multiplier\":\"2\"}}]", "{}"));
            Assert.Contains("execute 块", error);
        }

        [Fact]
        public void ShapeLock_ExecuteOutsideDamageBlock_IsRejected()
        {
            string error = MigrateErr(Slim("CUST_EXEC_WRONG_KIND",
                "[{\"kind\":\"apply_debuff\",\"params\":{\"stat\":\"slow\",\"value\":\"20\",\"duration\":\"3\",\"execute\":\"1\"}}]", "{}"));
            Assert.Contains("只许挂 damage 块", error);
        }

        [Fact]
        public void ShapeLock_ExecuteFlagMustBeZeroOrOne()
        {
            string error = MigrateErr(Slim("CUST_EXEC_FLAG",
                "[{\"kind\":\"damage\",\"params\":{\"scale\":\"2\",\"type\":\"slash\",\"execute\":\"2\"}}]", "{}"));
            Assert.Contains("只接受 0/1", error);
        }

        [Fact]
        public void ShapeLock_ExecuteZeroWithHpThreshold_IsRejected()
        {
            string error = MigrateErr(Slim("CUST_EXEC_ZERO_HP",
                "[{\"kind\":\"damage\",\"params\":{\"scale\":\"2\",\"type\":\"slash\",\"execute\":\"0\",\"hp_threshold\":\"0.3\"}}]", "{}"));
            Assert.Contains("execute=0", error);
        }

        [Fact]
        public void ShapeLock_HpThresholdOverCap_IsRejected()
        {
            string error = MigrateErr(Slim("CUST_EXEC_HP_CAP",
                "[{\"kind\":\"damage\",\"params\":{\"scale\":\"2\",\"type\":\"slash\",\"execute\":\"1\",\"hp_threshold\":\"0.5\"}}]", "{}"));
            Assert.Contains("hp_threshold", error);
        }

        [Fact]
        public void ShapeLock_ExecuteMultiplierOutOfRange_IsRejected()
        {
            string error = MigrateErr(Slim("CUST_EXEC_SCALE",
                "[{\"kind\":\"damage\",\"params\":{\"scale\":\"5\",\"type\":\"slash\",\"execute\":\"1\",\"hp_threshold\":\"0.3\"}}]", "{}"));
            Assert.Contains("处决倍率", error);
        }

        [Fact]
        public void ShapeLock_TwoExecuteDamageBlocks_AreRejected()
        {
            // B6/B9：窗口技能级生效 ⇒ 至多 1 个 execute=1 damage 块（含 empower 嵌套，同一 payloads 列表）
            string error = MigrateErr(Slim("CUST_EXEC_TWO",
                "[{\"kind\":\"damage\",\"params\":{\"scale\":\"2\",\"type\":\"slash\",\"execute\":\"1\",\"hp_threshold\":\"0.3\"}},"
                + "{\"kind\":\"damage\",\"params\":{\"scale\":\"2\",\"type\":\"pierce\",\"execute\":\"1\",\"hp_threshold\":\"0.2\"}}]", "{}"));
            Assert.Contains("至多 1 个", error);
        }

        [Fact]
        public void ShapeLock_ExecuteZeroWithoutHp_IsAccepted()
        {
            // 正控（防负控空转）：execute=0 且不带 hp 是**合法**的（等价于没开处决）
            ForgeJsonValue v4 = MigrateOk(Slim("CUST_EXEC_OFF",
                "[{\"kind\":\"damage\",\"params\":{\"scale\":\"1\",\"type\":\"slash\",\"execute\":\"0\"}}]", "{}"));
            Assert.Equal("0", v4.Member("payloads").Items[0].Member("params").StringOr("execute", ""));
        }

        // ---------------------------------------------------------------- 夹具

        private static string Slim(string id, string payloadsJson, string finisherJson)
        {
            return "{\"skill_id\":\"" + id + "\",\"type\":\"active\",\"name\":\"" + id + "\",\"school\":\"强攻\","
                   + "\"targeting\":\"enemy_front_single\",\"target_params\":{},\"delivery\":\"instant\","
                   + "\"payloads\":" + payloadsJson + ",\"finisher_window\":" + finisherJson + ",\"def_version\":1}";
        }

        private static string SlimZone(string id, string payloadsJson, string finisherJson)
        {
            return "{\"skill_id\":\"" + id + "\",\"type\":\"active\",\"name\":\"" + id + "\",\"school\":\"强攻\","
                   + "\"targeting\":\"self\",\"target_params\":{},\"delivery\":\"persistent_zone\","
                   + "\"delivery_params\":{\"duration\":\"6\"},"
                   + "\"payloads\":" + payloadsJson + ",\"finisher_window\":" + finisherJson + ",\"def_version\":1}";
        }

        private static string LibraryText(string defJson)
        {
            return "{\"version\":1,\"skills\":[" + defJson + "]}";
        }

        /// <summary>跑整库迁移（含「校验后提交」的 ValidateMigrated），成功返回迁移后的单条定义。</summary>
        private static ForgeJsonValue MigrateOk(string defJson)
        {
            string stagedText;
            ForgeMigrationReport report;
            string error;
            Assert.True(ForgeSkillMigrator.TryMigrateLibrary(LibraryText(defJson), out stagedText, out report, out error), error);
            int version;
            List<ForgeJsonValue> defs;
            Assert.True(ForgeSkillJson.TryParseLibrary(stagedText, out defs, out version, out error), error);
            Assert.Single(defs);
            return defs[0];
        }

        /// <summary>同上，但期望被拒，返回错误文案（负控空转时给出显式失败）。</summary>
        private static string MigrateErr(string defJson)
        {
            string stagedText;
            ForgeMigrationReport report;
            string error;
            bool ok = ForgeSkillMigrator.TryMigrateLibrary(LibraryText(defJson), out stagedText, out report, out error);
            Assert.False(ok, "负控未被拒（形状锁空转）");
            Assert.False(string.IsNullOrEmpty(error), "被拒但没给错误文案");
            return error;
        }
    }
}
