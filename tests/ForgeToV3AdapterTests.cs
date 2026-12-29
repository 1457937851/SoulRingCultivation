using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4a-2（A1/A2）：**内置库边界适配器** ForgeToV3Adapter 的验收面。
    ///
    /// 口径（规格 §0 C-表 / §2 映射矩阵 / §8 B14 / §9 B15）：
    ///  ① JSON 重组复用 <c>SkillDefV3Json.TryDeserialize</c>（不是逐字段映射；ShallowCopy 的 9 字段债绕开）；
    ///  ② 只插 <see cref="SkillBaselineFile.TryParse"/> 内置库边界（用户库/注册表仍走 codec 的 v3 读侧，双轨）；
    ///  ③ 三条合成/逆合成：execute→FinisherWindow（cost=15 过渡）、launch 4 条逆合成 launch_projectile、
    ///     dash 块逆合成 delivery=dash_move；根键重建（spirit_drain_per_sec/radius/tick_interval/window）；
    ///  ④ 被动 504 条 verbatim；
    ///  ⑤ **A2 验收门**：staged v4 全库 1082 条经适配器后全部可编译进原语计划。
    /// </summary>
    public sealed class ForgeToV3AdapterTests
    {
        // ============================================================================================
        // ⑤ A2 验收门：1082 条全绿编译
        // ============================================================================================

        [Fact]
        public void StagedV4_AdaptsAll1082_AndEveryActiveCompiles()
        {
            List<SkillDefV3> defs;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptLibrary(StagedV4Text(), out defs, out error), error);
            Assert.Equal(1562, defs.Count);
            Assert.Equal(1562, defs.Select(d => d.SkillId).Distinct(StringComparer.Ordinal).Count());

            var failures = new List<string>();
            int active = 0;
            foreach (var def in defs)
            {
                Assert.False(string.IsNullOrEmpty(def.SkillId));
                if (def.Kind != SkillDefKind.Active) continue;
                active++;
                SkillPrimitivePlan plan;
                string compileError;
                if (!SkillDefV3Downcast.TryCompile(def, out plan, out compileError))
                    failures.Add(def.SkillId + "：" + compileError);
            }
            Assert.Equal(578, active);
            Assert.True(failures.Count == 0, "适配后编译失败（A2 验收门）：" + string.Join(" | ", failures));
        }

        [Fact]
        public void Passive504_AreVerbatim()
        {
            List<SkillDefV3> adapted;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptLibrary(StagedV4Text(), out adapted, out error), error);
            List<SkillDefV3> origin;
            Assert.True(SkillForgeLibraryCodec.TryParse(V3Text(), out origin, out error), error);
            var originById = origin.ToDictionary(d => d.SkillId, StringComparer.Ordinal);

            int passives = 0;
            foreach (var def in adapted)
            {
                if (def.Kind != SkillDefKind.Passive) continue;
                passives++;
                SkillDefV3 before = originById[def.SkillId];
                // def_version 由迁移器抬到 4（版本面对齐后再比），其余键必须逐字节相同
                int keep = def.DefVersion;
                def.DefVersion = before.DefVersion;
                Assert.Equal(SkillDefV3Json.Serialize(before), SkillDefV3Json.Serialize(def));
                def.DefVersion = keep;
            }
            Assert.Equal(984, passives);
        }

        // ============================================================================================
        // ③ 合成 / 逆合成 / 根键重建
        // ============================================================================================

        [Fact]
        public void Execute_SynthesizesFinisherWindow_FromDamageAttribute_AndNeutralizesOutput()
        {
            SkillDefV3 def = AdaptOne("W05_A02a");
            Assert.NotNull(def.FinisherWindow);
            Assert.True(def.FinisherWindow.Enabled);
            Assert.Equal(SkillFinisherTrigger.LowHp, def.FinisherWindow.Trigger);
            // 标准分批 a（conform）：W05_A02a hp_threshold 源库 0.3 → 0.1（群体治理帽），适配器照搬。
            Assert.Equal(0.1f, def.FinisherWindow.HpThreshold, 3);
            // A1①：multiplier 取 damage 块 scale（处决倍率披 scale 外衣）
            Assert.Equal(2f, def.FinisherWindow.Multiplier, 3);
            Assert.True(def.FinisherWindow.Execute);
            // B14：适配器合成 cost=15 过渡（基线三条原值），保 lint/budget 绿至积分引擎片
            Assert.Equal(ForgeToV3Adapter.ExecuteTransitionCost, def.FinisherWindow.Cost, 3);

            // A1②③：marker damage 块照常出料，但 scale 钉 "1"（中性）+ execute/hp_threshold 两键剥掉
            SkillDefPayloadV3 damage = Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.Damage, damage.Kind);
            Assert.Equal("1", damage.Params["scale"]);
            Assert.Equal("slash", damage.Params["type"]);
            Assert.False(damage.Params.ContainsKey("execute"));
            Assert.False(damage.Params.ContainsKey("hp_threshold"));
            // 41 条 instant→zone 之一：duration=0 = 无限存续（4c-1 接语义）
            Assert.Equal(SkillDelivery.PersistentZone, def.Delivery);
            Assert.Equal("0", def.DeliveryParams["duration"]);
            Assert.Equal("1", def.DeliveryParams[SkillParamRules.ToggleOriginParamKey]);
        }

        [Fact]
        public void Execute_PerRowValuesPreserved_NotNormalizedToMetaDefaults()
        {
            // C20：W06_A07a hp_threshold / multiplier 非默认，禁归一
            // 标准分批 b（2026-12-10）调值：0.15/3.0 → 0.1/2.0（仍非默认，本条仍守「禁归一」）
            SkillDefV3 def = AdaptOne("W06_A07a");
            Assert.NotNull(def.FinisherWindow);
            Assert.Equal(0.1f, def.FinisherWindow.HpThreshold, 3);
            Assert.Equal(2f, def.FinisherWindow.Multiplier, 3);
            Assert.Equal(SkillDelivery.Instant, def.Delivery);

            // A1 乙案：并入现有 damage 块的处决属性同样中性化出料（scale=3 → "1"，两键剥掉），
            // 其余块（apply_debuff vuln）原样 —— 故与原 v3 定义位级等价（golden oracle 零差异）。
            SkillDefPayloadV3 damage = null;
            foreach (SkillDefPayloadV3 p in def.Payloads)
            {
                if (p.Kind == SkillPayloadKind.Damage) damage = p;
            }
            Assert.NotNull(damage);
            Assert.Equal("1", damage.Params["scale"]);
            Assert.Equal("pierce", damage.Params["type"]);
            Assert.False(damage.Params.ContainsKey("execute"));
            Assert.False(damage.Params.ContainsKey("hp_threshold"));
        }

        [Fact]
        public void Launch_ReversesToEmpowerAttackPayload()
        {
            // S5a 恢复自 4c8d08fa^（launch_projectile 运行期恢复同批把这份逆合成锁恢复）。
            SkillDefV3 def = AdaptOne("W01_A01a");
            Assert.Equal(SkillDelivery.Empower, def.Delivery);
            Assert.Empty(def.DeliveryParams);
            Assert.NotNull(def.Empower);
            Assert.Equal(SkillDefWindowType.Time, def.Empower.WindowType); // v4 缺省 time ≠ v3 缺省 either
            Assert.Equal(6f, def.Empower.WindowTime, 3);
            Assert.NotNull(def.Empower.AttackPayload);
            Assert.Equal(SkillPayloadKind.LaunchProjectile, def.Empower.AttackPayload.Kind);
            Assert.Equal("auto", def.Empower.AttackPayload.Params["direction"]);
            // 标准分批 a（重表达）：W01_A01a 载荷 scale 1 → 2.4；标准分批 b（2026-12-10）：2.4 → 1.52
            // [规格同步 · 2026-12-22 负分调值] 1.52 → 0.64（乙组 14 条赋能 scale 再削）
            Assert.Equal("0.64", def.Empower.AttackPayload.Params["scale"]);
            Assert.Equal("slash", def.Empower.AttackPayload.Params["type"]);
            // 老缺省（speed 20 / radius 1.2 / pierce 1）不落键 —— 与 v3 原定义逐键同形
            Assert.False(def.Empower.AttackPayload.Params.ContainsKey("speed"));
            Assert.False(def.Empower.AttackPayload.Params.ContainsKey("radius"));
            Assert.False(def.Empower.AttackPayload.Params.ContainsKey("pierce"));
            Assert.Empty(def.Payloads);
        }

        [Fact]
        public void Dash_ReversesToDeliveryDashMove()
        {
            SkillDefV3 def = AdaptOne("W01_A04a");
            Assert.Equal(SkillDelivery.DashMove, def.Delivery);
            Assert.Equal("12", def.DeliveryParams["distance"]);
            Assert.Equal("22", def.DeliveryParams["speed"]);
            Assert.Equal("aim_point", def.DeliveryParams["distance_mode"]);
            // dash 块被投送层吃掉，不许留在 payloads（v3 没有 dash 载荷 kind）
            Assert.DoesNotContain(def.Payloads, p => string.Equals(SkillV2Enums.ToWire(p.Kind), "dash", StringComparison.Ordinal));
            Assert.Single(def.Payloads);
        }

        [Fact]
        public void Zone_KeepsDrainPctToggleOrigin_AndRebuildsRadiusAndTick()
        {
            SkillDefV3 def = AdaptOne("W07_A07a");
            Assert.Equal(SkillDelivery.PersistentZone, def.Delivery);
            // v4 的 trigger_on_enter 词表 "trap" → v3 的 0/1 开关键（IsFlagOn 只认字面 "1"）
            Assert.Equal("1", def.DeliveryParams["trigger_on_enter"]);
            Assert.Equal("1", def.DeliveryParams["tick_interval"]);       // v4 缺省省键，v3 缺键=0 会改语义
            Assert.Equal("4", def.TargetParams["radius"]);                 // 半径归宿 = target_params（单归宿逆迁移）
            Assert.False(def.DeliveryParams.ContainsKey("radius"));
            // 两块都显式 on_cast（trap 全块写键，A6-R）
            Assert.All(def.Payloads, p => Assert.Equal("on_cast", p.Timing));

            SkillDefV3 zone = AdaptOne("W05_A03a");
            // [规格同步 · 2026-12-26 恢复持续扣魂] 恢复 toggle.drain_per_sec=6（hp）⇒ v4 产出 drain_hp_pct=5，适配器回投影该键
            Assert.Equal("5", zone.DeliveryParams["drain_hp_pct"]);
            Assert.Equal("1", zone.DeliveryParams[SkillParamRules.ToggleOriginParamKey]);
        }

        [Fact]
        public void Projectile_InverseShape_WeaponAndVanilla()
        {
            SkillDefV3 weapon = AdaptOne("W01_A12a");
            Assert.Equal(SkillDelivery.Projectile, weapon.Delivery);
            Assert.Equal("sword_iron", weapon.DeliveryParams["weapon_prefab"]);
            Assert.Equal("2.5", weapon.DeliveryParams["weapon_scale"]);
            Assert.False(weapon.DeliveryParams.ContainsKey("shape_kind"));
            Assert.False(weapon.DeliveryParams.ContainsKey("shape"));
            Assert.Equal("1", weapon.DeliveryParams["fall"]);
            Assert.Equal("18", weapon.DeliveryParams["speed"]);

            SkillDefV3 vanilla = AdaptOne("W18_A03a");
            Assert.Equal("flintspear_projectile", vanilla.DeliveryParams[SkillVanillaProjectileCatalog.ParamKey]);
            Assert.Equal("1", vanilla.DeliveryParams["pierce"]);
            Assert.False(vanilla.DeliveryParams.ContainsKey("weapon_prefab"));
        }

        [Fact]
        public void ChannelAndReactive_RebuildRequiredDeliveryParams()
        {
            SkillDefV3 channel = AdaptOne("W01_A02a");
            // 模块组装化批 B5a：万剑归宗不再是「无载体引导」（legacy channel_hold wire）而是**引导×投射物**：
            // 作者载体 projectile 保留 + `channel_hold="1"` 修饰键 + 共享键 duration/lock_move，
            // 投射物参数（speed 24 / interval 0.5 tick / guide_orbit）一个都不许被吞。
            Assert.Equal(SkillDelivery.Projectile, channel.Delivery);
            Assert.Equal("1", channel.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey]);
            Assert.Equal("6", channel.DeliveryParams["duration"]);
            Assert.Equal("0", channel.DeliveryParams["lock_move"]);   // move_policy=free ⇒ lock_move=0
            Assert.Equal("24", channel.DeliveryParams["speed"]);
            Assert.Equal("0.5", channel.DeliveryParams["interval"]);
            Assert.Equal("1", channel.DeliveryParams["guide_orbit"]);
            Assert.False(channel.DeliveryParams.ContainsKey("orbit_facing"), "orbit_facing 缺省 down ⇒ 稀疏省键");
            Assert.False(channel.DeliveryParams.ContainsKey("count"), "count=1 是缺省 ⇒ 稀疏省键");
            Assert.Equal(11f, channel.SpiritDrainPerSec, 3);            // trigger.drain_per_sec → 根键

            SkillDefV3 reactive = AdaptOne("W01_A06a");
            // 片 B6-a（乙案）：受击回触发层 —— 载体槽解放（作者载体 instant），受击语义走 delivery_params 修饰键
            Assert.Equal(SkillDelivery.Instant, reactive.Delivery);
            Assert.Equal("1", reactive.DeliveryParams["reactive_window"]);   // flag 族 wire 钉 "1"
            Assert.Equal("on_block", reactive.DeliveryParams["hit_timing"]);  // 缺键缺省 = 4 条内置行现行为
            Assert.Equal("5", reactive.DeliveryParams["window"]);             // 必需键：缺键编译失败
            Assert.Equal("1", reactive.DeliveryParams["charges"]);            // 缺省 0 会改语义 ⇒ 回填 1
        }

        [Fact]
        public void ReactiveTrigger_RejectsChainCarrier_WithExplicitError()
        {
            // 片 B6-c（O2 / 规格 m5）：适配器必须**显式拒** reactive + chain 载体，而不是静默回落到 instant。
            // 为什么不能静默回落：作者在工坊选了链弹，出料却变单体瞬发（受击投送只开 instant/projectile/zone），
            // 端内表现是「技能变成另一个技能」且无任何报错。本锁钉住拒收路径与文案（含技能 id，可定位到行）。
            string json = "{\"skills\":[{\"type\":\"active\",\"skill_id\":\"dd_probe_react_chain\",\"wuhun_id\":\"W01\","
                + "\"name\":\"链载体守卫探针\",\"school\":\"强攻\",\"targeting\":\"self\","
                + "\"trigger\":{\"kind\":\"reactive_window\",\"window\":5},"
                + "\"delivery\":{\"kind\":\"chain\"},"
                + "\"payloads\":[{\"kind\":\"damage\",\"params\":{\"scale\":\"1\",\"type\":\"blunt\"}}]}],"
                + "\"version\":2}";

            List<ForgeJsonValue> defs;
            int version;
            string parseError;
            Assert.True(ForgeSkillJson.TryParseLibrary(json, out defs, out version, out parseError), parseError);
            Assert.Single(defs);

            SkillDefV3 def;
            string error;
            Assert.False(ForgeToV3Adapter.TryAdaptDefinition(defs[0], out def, out error));
            Assert.Contains("chain 载体", error);
            Assert.Contains("dd_probe_react_chain", error);
            Assert.Null(def);
        }

        [Fact]
        public void NumbersAreStringifiedForRuntimeDictionaries()
        {
            // dash 的 distance/speed 在 v4 是裸数字；v3 参数字典必须全字符串
            SkillDefV3 dash = AdaptOne("W01_A04a");
            foreach (var kv in dash.DeliveryParams)
                Assert.False(SkillParamSyntax.IsNumber(kv.Value) == false && kv.Key == "distance", "distance 必须是字符串数字");
            Assert.IsType<string>(dash.DeliveryParams["distance"]);
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(dash, out plan, out error), error);
            Assert.Equal(12f, plan.Delivery.Distance, 3);
            Assert.Equal(22f, plan.Delivery.Speed, 3);
        }

        // ============================================================================================
        // ② 边界：只插内置库；用户库 v3 读侧不动
        // ============================================================================================

        [Fact]
        public void BuiltinBoundary_BranchesByDeclaredVersion()
        {
            // 版本门在边界（适配器只做形状变换）：片 4a-2 搬库后 CurrentVersion 已 = 2 ⇒ v4 库直读 1082 条；
            // 若以后有人把库版本再抬到 3，同一条路径会回到拒收分支 —— 两种状态下本用例都必须诚实反映边界口径。
            List<SkillDefV3> fromV4;
            string error;
            bool accepted = SkillBaselineFile.TryParse(StagedV4Text(), out fromV4, out error);
            int currentVersion = SkillBaselineFile.CurrentVersion;   // 局部变量防 const 折叠成不可达分支
            if (currentVersion >= ForgeToV3Adapter.SourceLibraryVersion)
            {
                Assert.True(accepted, error);
                Assert.Equal(1562, fromV4.Count);
            }
            else
            {
                Assert.False(accepted);
                Assert.Contains("高于当前支持版本", error);
            }

            List<SkillDefV3> fromV3;
            Assert.True(SkillBaselineFile.TryParse(V3Text(), out fromV3, out error), error);
            Assert.Equal(1562, fromV3.Count);   // [2026-12-25 条件型被动扩充批] v3 源追加 480 条新被动 ⇒ 1082 → 1562
            // v3 路径逐字节转发 codec（双轨：用户库/注册表仍读 v3 形状）
            Assert.Equal(SkillForgeLibraryCodec.Serialize(fromV3), SkillBaselineFile.Serialize(fromV3));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefV3 AdaptOne(string skillId)
        {
            List<SkillDefV3> defs;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptLibrary(StagedV4Text(), out defs, out error), error);
            SkillDefV3 def = defs.FirstOrDefault(d => string.Equals(d.SkillId, skillId, StringComparison.Ordinal));
            Assert.True(def != null, "找不到 " + skillId);
            return def;
        }

        private static string StagedV4Text()
        {
            string path = Path.Combine(RepoRoot(), ForgeSkillMigrator.StagedRelativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到随包 v4 库：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string V3Text()
        {
            string path = Path.Combine(RepoRoot(), ForgeSkillMigrator.SourceRelativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到归档的 v3 库：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
