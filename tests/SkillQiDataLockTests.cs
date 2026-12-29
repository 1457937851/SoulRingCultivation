using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 机制补齐波 · 批 3 · S1 · P1-15：剑气真弹体（`launch_projectile`）的**数据落位锁**（3 例）。
    ///
    /// 规格：mechanism-wave-batch3-spec.md R2 §2.5（T1-T4）/ §6 用例清单。
    /// 背景：载荷与运行时代码已在 main（melee-empower-qi `6fb821c`），本片**零代码**，只把 122 条草案里的
    /// `W01_A01a/b` 从 `empower.attack_payload.kind=damage` 换成 `launch_projectile`。
    ///
    /// 本文件的 JSON 常量 = `E:/tools/dd-backlog/skill-rewrite/skill-rewrite-merged.json` 改后的**逐字段快照**
    /// （122 条定义不在仓库跟踪面内，数据单入库前以本快照做形状锁；改数据而不同步本文件会当场红）。
    /// </summary>
    public sealed class SkillQiDataLockTests
    {
        /// <summary>W01_A01a（剑气斩，时间型 6s）改后快照。</summary>
        private const string W01A01aJson = "{\"skill_id\":\"W01_A01a\",\"wuhun_id\":\"W01\",\"type\":\"active\",\"school\":\"强攻\",\"name\":\"剑气斩\",\"display_desc\":\"【数值待定】挥剑引气，6 秒内每次普攻命中都会飞出一道月牙剑气，沿直线切过路径上的敌人（时间型）。\",\"desc_auto\":false,\"acquire_mode\":\"random\",\"min_ring\":1,\"fixed_ring\":0,\"weight\":1,\"targeting\":\"self\",\"target_params\":{},\"delivery\":\"empower\",\"delivery_params\":{},\"payloads\":[],\"special_handler\":\"\",\"cost_spirit\":15,\"cost_stamina\":0,\"cost_hp\":0,\"cd\":10,\"cooldown_group\":\"\",\"charges\":1,\"slot\":1,\"spirit_drain_per_sec\":0,\"dmg_scale\":1.5,\"enabled\":true,\"author\":\"draft\",\"def_version\":1,\"mode\":\"permanent\",\"trigger\":\"none\",\"chance\":1,\"icd\":0,\"template_ref\":\"\",\"anim_spec\":\"\",\"sound_key\":\"\",\"volume\":1,\"pitch\":1,\"vfx_preset\":\"\",\"vfx_color\":\"\",\"vfx_scale\":1,\"empower\":{\"window_type\":\"time\",\"window_time\":6,\"window_count\":0,\"repeat\":\"refresh\",\"attack_payload\":{\"kind\":\"launch_projectile\",\"params\":{\"direction\":\"auto\",\"scale\":\"1\",\"type\":\"slash\"}}},\"weapon_filter\":{\"filter\":\"melee_only\"}}";

        /// <summary>W01_A01b（剑气连，次数型 4 次）改后快照。</summary>
        private const string W01A01bJson = "{\"skill_id\":\"W01_A01b\",\"wuhun_id\":\"W01\",\"type\":\"active\",\"school\":\"强攻\",\"name\":\"剑气连\",\"display_desc\":\"【数值待定】挥剑引气，接下来 4 次普攻命中各飞出一道月牙剑气，沿直线切过路径上的敌人（次数型）。\",\"desc_auto\":false,\"acquire_mode\":\"random\",\"min_ring\":1,\"fixed_ring\":0,\"weight\":1,\"targeting\":\"self\",\"target_params\":{},\"delivery\":\"empower\",\"delivery_params\":{},\"payloads\":[],\"special_handler\":\"\",\"cost_spirit\":15,\"cost_stamina\":0,\"cost_hp\":0,\"cd\":10,\"cooldown_group\":\"\",\"charges\":1,\"slot\":1,\"spirit_drain_per_sec\":0,\"dmg_scale\":1.5,\"enabled\":true,\"author\":\"draft\",\"def_version\":1,\"mode\":\"permanent\",\"trigger\":\"none\",\"chance\":1,\"icd\":0,\"template_ref\":\"\",\"anim_spec\":\"\",\"sound_key\":\"\",\"volume\":1,\"pitch\":1,\"vfx_preset\":\"\",\"vfx_color\":\"\",\"vfx_scale\":1,\"empower\":{\"window_type\":\"count\",\"window_time\":0,\"window_count\":4,\"repeat\":\"refresh\",\"attack_payload\":{\"kind\":\"launch_projectile\",\"params\":{\"direction\":\"auto\",\"scale\":\"1\",\"type\":\"slash\"}}},\"weapon_filter\":{\"filter\":\"melee_only\"}}";

        /// <summary>T1：两条定义都能编译，且 `empower.attack_payload.kind` 是第 12 种载荷（真弹体，不再是附伤）。</summary>
        [Fact]
        public void QiDefs_CompileAsLaunchProjectile()
        {
            foreach (SkillDefV3 def in new[] { Def(W01A01aJson), Def(W01A01bJson) })
            {
                Assert.NotNull(def.Empower);
                Assert.NotNull(def.Empower.AttackPayload);
                Assert.Equal(SkillPayloadKind.LaunchProjectile, def.Empower.AttackPayload.Kind);
                Assert.Equal("auto", def.Empower.AttackPayload.Params["direction"]);
                Assert.Equal("1", def.Empower.AttackPayload.Params["scale"]);
                Assert.Equal("slash", def.Empower.AttackPayload.Params["type"]);

                SkillPrimitivePlan plan;
                string error;
                Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "剑气定义编译失败：" + error);
                Assert.NotNull(plan);
                Assert.Empty(plan.Payloads);   // 主载荷仍为空：载荷在 empower 旁表
            }

            // 源码锁：kind 的枚举 / wire 映射 / 反查至少三处（禁第二份 kind 字符串表）。
            string enums = ReadSource("src", "Core", "SkillV2Enums.cs");
            Assert.True(CountOf(enums, "LaunchProjectile") >= 3, "LaunchProjectile 在 SkillV2Enums.cs 出现少于 3 处");
        }

        /// <summary>T2：`weapon_filter.filter=melee_only` 必须保留（否则弓/弩命中也会发剑气，远程闸失效）。</summary>
        [Fact]
        public void QiDefs_KeepMeleeOnlyFilter()
        {
            foreach (SkillDefV3 def in new[] { Def(W01A01aJson), Def(W01A01bJson) })
            {
                Assert.NotNull(def.WeaponFilter);
                Assert.Equal(SkillDefWeaponFilter.MeleeOnly, def.WeaponFilter.Filter);

                SkillPrimitivePlan plan;
                string error;
                Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), error);
                Assert.NotNull(plan.Extras);
                Assert.NotNull(plan.Extras.WeaponFilter);
                Assert.Equal(SkillDefWeaponFilter.MeleeOnly, plan.Extras.WeaponFilter.Filter);
            }
        }

        /// <summary>
        /// T3：`launch_projectile` 参数包解析无脏值，且全缺省值都落在文档值域内
        /// （speed [1,60] / distance (0,40] / min_distance [0,5] / radius (0,12] / count [1,16]）。
        /// </summary>
        [Fact]
        public void QiDefs_LaunchLimitsInRange()
        {
            foreach (SkillDefV3 def in new[] { Def(W01A01aJson), Def(W01A01bJson) })
            {
                SkillLaunchParams p = SkillLaunchParams.Parse(def.Empower.AttackPayload.Params);
                Assert.False(p.Dirty);
                Assert.Equal(SkillLaunchParams.DirectionAuto, p.Direction);
                Assert.InRange(p.Speed, SkillLaunchParams.MinSpeed, SkillLaunchParams.MaxSpeed);
                Assert.InRange(p.Distance, 0.01f, SkillLaunchParams.MaxDistance);
                Assert.InRange(p.MinDistance, 0f, SkillLaunchParams.MaxMinDistance);
                Assert.InRange(p.Radius, 0.01f, SkillLaunchParams.MaxRadius);
                Assert.InRange(p.Count, SkillLaunchParams.MinRingCount, SkillLaunchParams.MaxRingCount);
                Assert.True(p.Pierce);
                Assert.Equal(SkillLaunchParams.DefaultSpeed, p.Speed, 3);
                Assert.Equal(SkillLaunchParams.DefaultDistance, p.Distance, 3);
                Assert.Equal(SkillLaunchParams.DefaultMinDistance, p.MinDistance, 3);
                Assert.Equal(SkillLaunchParams.DefaultRadius, p.Radius, 3);
                Assert.Equal(SkillLaunchParams.DefaultRingCount, p.Count);
            }
        }

        private static SkillDefV3 Def(string json)
        {
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out def, out error), "快照反序列化失败：" + error);
            Assert.NotNull(def);
            return def;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }
    }
}
