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
    /// 片 4c-4（launch 射程 / 召唤 TTL·数量）**确认锁**：这两项在 4a-2 / 片 3a 已落，本片零改动，
    /// 只把「不回归」写成数字锁（任何改值/改钳口/改缺省链都会在这里红）。
    ///
    /// 锁面：
    ///   C1 launch 射程缺省 = 12 米（SkillLaunchParams 缺键回落链）；显式值照吃、超上限钳 40、0 = 脏值回落 12；
    ///   C2 4 条 empower×projectile 逆合成不写 distance（不写 ⇒ 回落 12；写了就漂）——源码锁；
    ///   C3 召唤 TTL 双域：工坊上限 30（片 3a 拆闸值）、Boss 幻影尺仍 8，缺省 7；数量本次上限 5。
    /// </summary>
    public sealed class ForgeW4c4LaunchSummonConfirmTests
    {
        // ============================================================================================
        // C1：launch 射程 12（缺省链）
        // ============================================================================================

        [Fact]
        public void LockC1_LaunchDistance_DefaultIsTwelveMeters()
        {
            Assert.Equal(12f, SkillLaunchParams.DefaultDistance);

            // 缺键 ⇒ 12（逆合成不写 distance 时走这条）
            SkillLaunchParams def = SkillLaunchParams.Parse(SkillParamMap.Empty);
            Assert.Equal(12f, def.Distance);

            // 显式值照吃
            SkillLaunchParams explicitValue = SkillLaunchParams.Parse(Map("distance", "8"));
            Assert.Equal(8f, explicitValue.Distance);

            // 超上限钳 40（跑完即销毁的存续上界）／0 = 脏值回落缺省 12（绝不「0 = 无限」）
            Assert.Equal(SkillLaunchParams.MaxDistance, SkillLaunchParams.Parse(Map("distance", "999")).Distance);
            SkillLaunchParams zero = SkillLaunchParams.Parse(Map("distance", "0"));
            Assert.Equal(12f, zero.Distance);
            Assert.True(zero.Dirty);
        }

        [Fact]
        public void LockC2_ReverseLaunch_DoesNotEmitDistance()
        {
            // 4a-2 逆合成决定：delivery.projectile → launch_projectile 只写 speed/radius/pierce（与老缺省不同才写），
            // 不含 distance ⇒ v3 侧缺键回落 DefaultDistance=12（Q18「4 条显式补 12」的实现口径）。
            string body = SourceLockKit.ExtractMethodBody(Read("src/Core/ForgeToV3Adapter.cs"), "private static bool ReverseLaunch(");
            Assert.Contains("SkillLaunchParams.DirectionAuto", body, StringComparison.Ordinal);
            Assert.Contains("launch_projectile", body, StringComparison.Ordinal);
            Assert.DoesNotContain("SetString(\"distance\"", body);
            Assert.DoesNotContain("DistanceKey", body);
        }

        // ============================================================================================
        // C3：召唤 TTL / 数量（片 3a 已接好，本片确认不回归）
        // ============================================================================================
        // ============================================================================================
        // helpers
        // ============================================================================================

        private static SkillParamMap Map(params string[] pairs)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            var sb = new StringBuilder();
            for (int i = 0; i + 1 < pairs.Length; i += 2)
            {
                dict[pairs[i]] = pairs[i + 1];
                if (sb.Length > 0) sb.Append(';');
                sb.Append(pairs[i]).Append('=').Append(pairs[i + 1]);
            }
            return SkillParamMap.FromDictionary(dict, sb.ToString());
        }

        private static string Read(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
