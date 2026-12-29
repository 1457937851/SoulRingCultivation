using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4b（D4 反向锁）：适配器「**删除键 → 默认值重建**」这条路径的漂移锁。
    ///
    /// 背景（规格 ¥2 映射矩阵「丢失根键重建」+ 交接单 D4）：v4 五层模型迁移**删掉了三个 v3 根键**，
    /// 适配器**不显式写回**，重建值唯一来源 = <see cref="SkillDefV3"/> 字段初始化器的缺省值：
    /// <list type="bullet">
    /// <item>`mode`（578 条 active 行的 `permanent`）→ <see cref="SkillDefV3.PassiveMode"/> 缺省 Permanent；</item>
    /// <item>`gcd`（113 条显式 `false`）→ <see cref="SkillDefV3.GcdEnabled"/> 缺省 false；</item>
    /// <item>`channel`（10 条 W22 行的全缺省 channel 对象）→ <see cref="SkillDefV3.Channel"/> 缺省实例；</item>
    /// <item>`trigger.window`/`trigger.charges` 缺键（W01_A06a / W19_A06a 等 reactive_window 行）→
    ///   <see cref="ForgeModelDefaults.TriggerWindow"/>/<see cref="ForgeModelDefaults.TriggerCharges"/>。</item>
    /// </list>
    ///
    /// 为什么要锁：oracle（ForgeGoldenEquivalenceTests）只锁**计划级 diff 类目**，默认值改动若不改变计划
    /// （如 `GcdEnabled` 只影响 GCD 闸、`PassiveMode` 只影响被动注册分支），oracle 全绿而适配器已静默漂移。
    /// 本类把「默认值」当**契约**钉死：将来谁改 <c>SkillDefV3</c>/<c>ForgeModelDefaults</c> 的缺省值，
    /// 这里必红，逼他重新审视「迁移删掉的键要不要随之重定」。
    ///
    /// 三层锁（缺一不可）：
    ///  ① **源头证据**：随包 v4 库逐条实读 —— 确认 `gcd`/`channel` 键全库不存在、578 条 active 无 `mode`
    ///     （即重建路径**确实**被走）；若哪天迁移器开始写显式键，本层立刻红（重建面失效需重新评估）。
    ///  ② **默认值面**：`new SkillDefV3()` + `ForgeModelDefaults` 常量逐字锁（拍板值字面，不引用枚举别名反查）。
    ///  ③ **端到端面**：全库 1082 条适配后 —— 578 条 active 的 PassiveMode 恒 Permanent、全库 GcdEnabled 恒 false、
    ///     10 条 W22 行的 Channel 与缺省实例**逐字段相等**、reactive_window 缺键行回填 window=5/charges=1。
    /// </summary>
    public sealed class ForgeAdapterDefaultRebuildTests
    {
        // ============================================================================================
        // ② 默认值面（改一行缺省值 → 这里红）
        // ============================================================================================

        [Fact]
        public void SkillDefV3_FieldDefaults_AreTheRebuildContract()
        {
            var fresh = new SkillDefV3();

            // mode → PassiveMode：578 条 active 行迁移时删 'mode'，重建靠这条缺省。
            Assert.Equal(PassiveMode.Permanent, fresh.PassiveMode);
            Assert.Equal("permanent", SkillV2Enums.ToWire(fresh.PassiveMode));

            // gcd → GcdEnabled：v3 库 113 条显式 false，v4 全库无 'gcd' 键。
            Assert.False(fresh.GcdEnabled);

            // channel → Channel：10 条 W22 行的全缺省 channel 对象删除后由缺省实例补位（**非 null**）。
            Assert.NotNull(fresh.Channel);
            Assert.Equal(0f, fresh.Channel.Duration);
            Assert.Equal(0f, fresh.Channel.Min);
            Assert.Equal("locked", fresh.Channel.MovePolicy);
            Assert.Equal(0f, fresh.Channel.MoveSlowMult);
            Assert.Equal("none", fresh.Channel.TurnPolicy);
            Assert.Equal("on_release", fresh.Channel.ReleaseMode);
            Assert.False(fresh.Channel.ReleaseOnInterrupt);
            Assert.NotNull(fresh.Channel.Drain);
            Assert.Equal(SkillDefCurveKind.Linear, fresh.Channel.Drain.Kind);
            Assert.Equal(0f, fresh.Channel.Drain.Rate);
            Assert.Equal(0f, fresh.Channel.Drain.Cap);
        }

        [Fact]
        public void ForgeModelDefaults_TriggerRebuildDefaults_AreTheRebuildContract()
        {
            // reactive_window 缺键行（W01_A06a / W19_A06a）回填值 = v3 原值 5 / 1（实读 v3 归档库核对过）。
            Assert.Equal(5d, ForgeModelDefaults.TriggerWindow);
            Assert.Equal(1d, ForgeModelDefaults.TriggerCharges);
            // channel_hold 行：duration 缺省 0；move_policy 缺省 free（= 写 lock_move=0）；drain 缺省 0（= 不写键）。
            Assert.Equal(0d, ForgeModelDefaults.TriggerDuration);
            Assert.Equal("free", ForgeModelDefaults.TriggerMovePolicy);
            Assert.Equal(0d, ForgeModelDefaults.TriggerDrainPerSec);
        }

        // ============================================================================================
        // ① 源头证据：v4 库确实没有这些键（重建路径被走）
        // ============================================================================================

        [Fact]
        public void ShippedV4_HasNoGcdNoChannel_AndActivesHaveNoMode()
        {
            List<ForgeJsonValue> skills = ShippedV4Skills();
            Assert.Equal(1562, skills.Count);

            int active = 0;
            int passiveWithMode = 0;
            var offenders = new List<string>();
            for (int i = 0; i < skills.Count; i++)
            {
                ForgeJsonValue entry = skills[i];
                string skillId = entry.StringOr("skill_id", "?");
                if (entry.Member("gcd") != null) offenders.Add(skillId + "：仍带 gcd 键");
                if (entry.Member("channel") != null) offenders.Add(skillId + "：仍带 channel 键");
                bool isPassive = string.Equals(entry.StringOr("type", "active"), "passive", StringComparison.Ordinal);
                if (isPassive)
                {
                    if (entry.Member("mode") != null) passiveWithMode++;
                }
                else
                {
                    active++;
                    if (entry.Member("mode") != null) offenders.Add(skillId + "：active 行仍带 mode 键（迁移应已删除）");
                }
            }

            Assert.True(offenders.Count == 0,
                "v4 库出现了本该被删的键 ⇒ 适配器的「默认值重建」面失效，须重新评估（D4 契约）："
                + string.Join(" | ", offenders));
            Assert.Equal(578, active);
            // 984 条被动 mode 是 verbatim 保留（不是重建），数量对账防「被动被误删 mode」。[2026-12-25 条件型被动扩充批] 504 → 984
            Assert.Equal(984, passiveWithMode);
        }

        // ============================================================================================
        // ③ 端到端面：适配输出 == 原 v3 值（默认值重建等价）
        // ============================================================================================

        [Fact]
        public void Adapted1082_RebuildsMode_Gcd_ChannelFromDefaults()
        {
            List<SkillDefV3> defs;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptLibrary(ShippedV4Text(), out defs, out error), error);
            Assert.Equal(1562, defs.Count);

            int active = 0;
            var offenders = new List<string>();
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                // 全库：gcd 键删了 ⇒ 恒 false（113 条原显式 false 靠缺省重建；其余 969 条本就无键）。
                if (def.GcdEnabled) offenders.Add(def.SkillId + "：GcdEnabled 重建为非缺省值");

                // 全库：Channel 恒非 null（v3 侧 `channel` 也是「恒有实例」语义，重建不得变 null）。
                if (def.Channel == null) offenders.Add(def.SkillId + "：Channel 重建为 null");
                else if (!IsDefaultChannel(def.Channel)) offenders.Add(def.SkillId + "：Channel 重建后偏离缺省实例");

                if (def.Kind != SkillDefKind.Active) continue;
                active++;
                // 578 条 active 的 mode 键删了 ⇒ 恒 Permanent。
                if (def.PassiveMode != PassiveMode.Permanent)
                    offenders.Add(def.SkillId + "：PassiveMode 重建为 " + SkillV2Enums.ToWire(def.PassiveMode));
            }

            Assert.Equal(578, active);
            Assert.True(offenders.Count == 0,
                "适配器「默认值重建」结果偏离契约（默认值被改动过一次？）："
                + string.Join(" | ", FirstOffenders(offenders, 12)));
        }

        [Fact]
        public void AdaptedW22TenRows_ChannelEqualsDefaultInstance()
        {
            List<SkillDefV3> defs;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptLibrary(ShippedV4Text(), out defs, out error), error);

            // v3 归档里只有这 10 行带 `channel` 对象（且全部是全缺省值）⇒ 删键后等价性最脆弱的一批。
            string[] ids =
            {
                "W22_A01a", "W22_A02a", "W22_A03a", "W22_A04a", "W22_A05a",
                "W22_A06a", "W22_A07a", "W22_A08a", "W22_A09a", "W22_A10a"
            };
            for (int i = 0; i < ids.Length; i++)
            {
                SkillDefV3 def = FindDef(defs, ids[i]);
                Assert.True(IsDefaultChannel(def.Channel), ids[i] + " 的 Channel 不再等于缺省实例（D4 契约破坏）");
            }
        }

        // ============================================================================================
        // ④ zone 三键默认重建（4b 链复核新发现：迁移把「半径 == 10」省键，半径靠 ZoneRadius 恢复）
        // ============================================================================================

        [Fact]
        public void ZoneDefaults_AreTheOnlySourceForSparsifiedZoneRows()
        {
            // 迁移把 zone.radius == 10 的行省键（v3 里这些行的半径住在 target_params.radius=10）；
            // 适配器缺键时回填 ForgeModelDefaults.ZoneRadius。这两条行是**唯一**靠缺省恢复半径的（全库实测）。
            Assert.Equal(10d, ForgeModelDefaults.ZoneRadius);
            Assert.Equal(8d, ForgeModelDefaults.ZoneDuration);
            Assert.Equal(1d, ForgeModelDefaults.ZoneTickInterval);

            List<SkillDefV3> defs;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptLibrary(ShippedV4Text(), out defs, out error), error);

            foreach (string id in new[] { "W01_A05a", "W19_A05a" })
            {
                SkillDefV3 def = FindDef(defs, id);
                string radius;
                Assert.True(def.TargetParams.TryGetValue("radius", out radius), id + " 缺 target_params.radius（zone 半径归 target 层）");
                Assert.Equal(10d, ParseNumber(radius, id + ".radius"));
            }

            // zone 行两键必须有值（v3 缺 key 会被当 interval=0 ⇒ 语义改变，故适配器恒回填）。
            var missing = new List<string>();
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def.Delivery != SkillDelivery.PersistentZone) continue;
                if (!def.DeliveryParams.ContainsKey("duration")) missing.Add(def.SkillId + "：缺 duration");
                if (!def.DeliveryParams.ContainsKey("tick_interval")) missing.Add(def.SkillId + "：缺 tick_interval");
            }
            Assert.True(missing.Count == 0, "zone 行缺 v3 必需键：" + string.Join(" | ", missing));
        }

        [Fact]
        public void AdaptedReactiveWindowRows_BackfillWindowAndChargesFromDefaults()
        {
            List<SkillDefV3> defs;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptLibrary(ShippedV4Text(), out defs, out error), error);

            // 两条缺键行：v3 原值 window=5/charges=1 == ForgeModelDefaults 缺省 ⇒ 回填即可等价。
            foreach (string id in new[] { "W01_A06a", "W19_A06a" })
            {
                SkillDefV3 def = FindDef(defs, id);
                Assert.True(def.DeliveryParams.ContainsKey("window"), id + " 缺 window 键");
                Assert.True(def.DeliveryParams.ContainsKey("charges"), id + " 缺 charges 键");
                Assert.Equal(5d, ParseNumber(def.DeliveryParams["window"], id + ".window"));
                Assert.Equal(1d, ParseNumber(def.DeliveryParams["charges"], id + ".charges"));
            }

            // 显式值行：window/charges 来自 trigger 层，不落缺省（防「缺省回填覆盖显式值」的反向错）。
            SkillDefV3 w18 = FindDef(defs, "W18_A01b");
            Assert.Equal(6d, ParseNumber(w18.DeliveryParams["window"], "W18_A01b.window"));
            Assert.Equal(3d, ParseNumber(w18.DeliveryParams["charges"], "W18_A01b.charges"));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static bool IsDefaultChannel(SkillDefChannelV3 channel)
        {
            if (channel == null) return false;
            if (channel.Drain == null) return false;
            return channel.Duration == 0f
                   && channel.Min == 0f
                   && string.Equals(channel.MovePolicy, "locked", StringComparison.Ordinal)
                   && channel.MoveSlowMult == 0f
                   && string.Equals(channel.TurnPolicy, "none", StringComparison.Ordinal)
                   && string.Equals(channel.ReleaseMode, "on_release", StringComparison.Ordinal)
                   && !channel.ReleaseOnInterrupt
                   && channel.Drain.Kind == SkillDefCurveKind.Linear
                   && channel.Drain.Rate == 0f
                   && channel.Drain.Cap == 0f;
        }

        private static double ParseNumber(string text, string what)
        {
            double value;
            Assert.True(double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value),
                what + " 不是数字：" + text);
            return value;
        }

        private static SkillDefV3 FindDef(List<SkillDefV3> defs, string skillId)
        {
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("找不到 " + skillId);
            return null;
        }

        private static List<string> FirstOffenders(List<string> offenders, int take)
        {
            if (offenders.Count <= take) return offenders;
            var head = offenders.GetRange(0, take);
            head.Add("……共 " + offenders.Count.ToString(CultureInfo.InvariantCulture) + " 条");
            return head;
        }

        private static List<ForgeJsonValue> ShippedV4Skills()
        {
            List<ForgeJsonValue> skills;
            int version;
            string error;
            Assert.True(ForgeSkillJson.TryParseLibrary(ShippedV4Text(), out skills, out version, out error), error);
            Assert.Equal(ForgeToV3Adapter.SourceLibraryVersion, version);
            return skills;
        }

        private static string ShippedV4Text()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包 v4 库：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
