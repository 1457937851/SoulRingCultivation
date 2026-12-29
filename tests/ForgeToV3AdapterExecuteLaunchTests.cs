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
    /// 片 4a-1R **D1 反向锁**：empower×projectile 子路径（<c>ReverseLaunch</c>）的 execute 中性化。
    ///
    /// 背景：主路径（<c>AdaptEffect</c>）对 <c>damage.execute=1</c> 的块会把 <c>scale</c> 钉 "1" 并剥掉
    /// <c>execute</c>/<c>hp_threshold</c> 两键；但 empower×projectile 走的是 <c>ReverseLaunch</c>，
    /// 该分支**先清空 effects 再自己拼 launch_projectile**，于是 main 循环的 <c>AdaptEffect</c> 根本轮不到它。
    /// 若此时原样抄 <c>scale</c>，则：合成窗口 <c>finisher_window.multiplier</c> 已承载处决倍率（如 2），
    /// 弹体普通命中还会再吃一次 <c>scale=2</c> ⇒ 阈值下的处决倍率**双计**。
    ///
    /// 三层锁：
    ///  ① execute=1 + scale=2 ⇒ launch_projectile 的 scale 必须是 "1"（中性），倍率只在合成窗口里；
    ///  ② execute/hp_threshold 不许漏进 launch_projectile（v3 白名单没这两键，verbatim 会编译红）；
    ///  ③ execute=0 ⇒ scale 原值 verbatim 保留、且不合成窗口（禁把「有 scale」当成处决信号）。
    ///
    /// 数据面零影响：现存 1082 条里 execute=1 的 3 条都不是 empower×projectile，本锁只钉未来可达的合成形状。
    /// </summary>
    public sealed class ForgeToV3AdapterExecuteLaunchTests
    {
        // ============================================================================================
        // ① ② execute=1：scale 中性化 + 倍率搬进合成窗口
        // ============================================================================================

        [Fact]
        public void LaunchExecute_PinsScaleNeutral_AndMultiplierGoesToFinisherWindow()
        {
            SkillDefV3 def = AdaptLaunch("W01_A01a", true, "2", "0.3");

            // 投送面：仍是 empower + launch_projectile 单载荷（ReverseLaunch 没被抢到主路径去）
            Assert.Equal(SkillDelivery.Empower, def.Delivery);
            Assert.NotNull(def.Empower);
            Assert.NotNull(def.Empower.AttackPayload);
            Assert.Equal(SkillPayloadKind.LaunchProjectile, def.Empower.AttackPayload.Kind);
            Assert.Empty(def.Payloads);

            // ① D1 核心：scale 钉 "1"（中性）—— 普通命中不再吃原倍率
            Assert.Equal("1", def.Empower.AttackPayload.Params["scale"]);
            // type 照旧透传
            Assert.Equal("slash", def.Empower.AttackPayload.Params["type"]);

            // ② execute/hp_threshold 不得漏进 launch_projectile（v3 白名单里没有它们）
            Assert.False(def.Empower.AttackPayload.Params.ContainsKey("execute"));
            Assert.False(def.Empower.AttackPayload.Params.ContainsKey("hp_threshold"));

            // 真实倍率唯一归宿 = 合成窗口
            Assert.NotNull(def.FinisherWindow);
            Assert.True(def.FinisherWindow.Enabled);
            Assert.True(def.FinisherWindow.Execute);
            Assert.Equal(SkillFinisherTrigger.LowHp, def.FinisherWindow.Trigger);
            Assert.Equal(0.3f, def.FinisherWindow.HpThreshold, 3);
            Assert.Equal(2f, def.FinisherWindow.Multiplier, 3);
            Assert.Equal(ForgeToV3Adapter.ExecuteTransitionCost, def.FinisherWindow.Cost, 3);
        }

        // ============================================================================================
        // ③ execute=0：原值保留、不合成窗口
        // ============================================================================================

        [Fact]
        public void LaunchExecuteZero_KeepsScaleVerbatim_AndNoFinisherWindow()
        {
            SkillDefV3 def = AdaptLaunch("W01_A01a", false, "2", "0.3");

            Assert.Equal(SkillDelivery.Empower, def.Delivery);
            Assert.NotNull(def.Empower);
            Assert.NotNull(def.Empower.AttackPayload);
            Assert.Equal(SkillPayloadKind.LaunchProjectile, def.Empower.AttackPayload.Kind);
            // scale 原值 verbatim（execute=0 时它就是普通倍率，中性化会改语义）
            Assert.Equal("2", def.Empower.AttackPayload.Params["scale"]);
            Assert.Null(def.FinisherWindow);
        }

        [Fact]
        public void LaunchScaleMatchesShipped_ExecuteZero_StaysSameShapeAsShippedRow()
        {
            // 对照随包真行（W01_A01a 现役值 scale="2.4" / 无 execute）：出料必须逐键不变。
            // 【标准分批 a · 2026-12-10】原用例写死 scale="1"（重表达前的根倍率写法）；重表达后该行块内倍率
            // 已是 2.4，写死 "1" 只会拿一份不存在的形状对照 ⇒ 改成从随包行取现役 scale（对照目的不变：
            // execute=0 时出料 verbatim，禁中性化）。
            SkillDefV3 shipped = Adapt(new ForgeJsonValue[] { ShippedRow("W01_A01a") });
            string shippedScale = shipped.Empower.AttackPayload.Params["scale"];
            // 标准分批 b（2026-12-10）调值：W01_A01a 块内 2.4 → 1.52
            // [规格同步 · 2026-12-22 负分调值] 1.52 → 0.64（乙组 14 条赋能 scale 再削）
            Assert.Equal("0.64", shippedScale);
            SkillDefV3 synthetic = AdaptLaunch("W01_A01a", false, shippedScale, "0.3");
            Assert.NotNull(shipped.Empower);
            Assert.NotNull(synthetic.Empower);
            Assert.Equal(shipped.Empower.AttackPayload.Params.Count, synthetic.Empower.AttackPayload.Params.Count);
            foreach (var kv in shipped.Empower.AttackPayload.Params)
                Assert.Equal(kv.Value, synthetic.Empower.AttackPayload.Params[kv.Key]);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>取随包 v4 库某一行，把 payloads[0].params 改造成 damage.execute 形状后适配。</summary>
        private static SkillDefV3 AdaptLaunch(string skillId, bool execute, string scale, string hpThreshold)
        {
            ForgeJsonValue node = ShippedRow(skillId);
            ForgeJsonValue payloads = node.Member("payloads");
            Assert.NotNull(payloads);
            ForgeJsonValue block = Assert.Single(payloads.Items);
            Assert.Equal("damage", block.StringOr("kind", ""));
            ForgeJsonValue prms = block.Member("params");
            Assert.NotNull(prms);
            prms.SetString("scale", scale);
            prms.SetNumber("execute", execute ? 1 : 0);
            prms.SetString("hp_threshold", hpThreshold);
            return Adapt(new[] { node });
        }

        private static SkillDefV3 Adapt(ForgeJsonValue[] nodes)
        {
            ForgeJsonValue node = Assert.Single(nodes);
            SkillDefV3 def;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptDefinition(node, out def, out error), error);
            return def;
        }

        private static ForgeJsonValue ShippedRow(string skillId)
        {
            List<ForgeJsonValue> skills;
            int version;
            string error;
            Assert.True(ForgeSkillJson.TryParseLibrary(ShippedV4Text(), out skills, out version, out error), error);
            Assert.Equal(1562, skills.Count);
            for (int i = 0; i < skills.Count; i++)
            {
                if (string.Equals(skills[i].StringOr("skill_id", ""), skillId, StringComparison.Ordinal))
                    return skills[i].Clone();
            }
            Assert.Fail("v4 库里找不到 " + skillId);
            return null;
        }

        private static string ShippedV4Text()
        {
            string path = Path.Combine(RepoRoot(), ForgeSkillMigrator.StagedRelativePath.Replace('/', Path.DirectorySeparatorChar));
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
