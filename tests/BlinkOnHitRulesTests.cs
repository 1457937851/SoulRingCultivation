using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C 波 · S3 · C8（闪身步之二：受击闪烁的方向 / 边界 / 门）xUnit 契约。
    ///
    /// 规格 = `E:/tools/dd-backlog/skill-rewrite/c-wave-spec.md` §8.2 G2/G4、§8.3-2/3、§8.6。
    /// 免伤层（伤害归零 + 层数核销 + 与弹反/固定减伤的顺序）在 <see cref="HitImmuneRulesTests"/>。
    ///
    /// <para>为什么方向解析值得单开一组用例：闪烁是**把玩家本体挪走**的动作，方向错 90° 的后果比数值错更糟
    /// （往怪堆里闪 / 闪下悬崖），而且这类错在端内极难稳定复现（受击时机、朝向、输入状态三者叠加）。
    /// 把「输入 → 攻击者反向 → 视线反向 → 兜底」四条优先级做成纯函数直测，是唯一能防回归的办法。</para>
    /// </summary>
    public sealed class BlinkOnHitRulesTests
    {
        // ============================================================================================
        // 一、方向解析（规格 G2 + m25：无输入朝攻击者反方向；无攻击者朝视线反方向）
        // ============================================================================================

        [Fact]
        public void ResolveDirection_InputWins_AndIsFlattenedAndNormalized()
        {
            // 输入带一个巨大的 Y（模拟上坡/飞行残留）也必须被拍平；长度 5 也必须归一
            DdVec3 dir = BlinkOnHitRules.ResolveDirection(
                new DdVec3(0f, 99f, 5f),
                new DdVec3(0f, 0f, 0f),
                hasAttacker: true,
                attackerPosition: new DdVec3(0f, 0f, -3f),
                viewForward: new DdVec3(1f, 0f, 0f));

            Assert.Equal(0f, dir.Y, 5);
            Assert.Equal(0f, dir.X, 5);
            Assert.Equal(1f, dir.Z, 5);           // 输入优先，且归一
        }

        [Fact]
        public void ResolveDirection_NoInput_BlinkAwayFromAttacker()
        {
            DdVec3 dir = BlinkOnHitRules.ResolveDirection(
                DdVec3.Zero,
                new DdVec3(10f, 2f, 10f),
                hasAttacker: true,
                attackerPosition: new DdVec3(10f, 2f, 4f),    // 怪在正南 6 米
                viewForward: new DdVec3(1f, 0f, 0f));         // 朝向别处也不影响

            Assert.Equal(0f, dir.X, 5);
            Assert.Equal(0f, dir.Y, 5);
            Assert.Equal(1f, dir.Z, 5);           // 远离攻击者 = 向北
        }

        [Fact]
        public void ResolveDirection_AttackerOnTopOfPlayer_FallsBackToViewReverse()
        {
            // 贴脸巨型怪/地面 AoE：水平距离 0 ⇒ 攻击者方向退化，回落视线反方向
            DdVec3 dir = BlinkOnHitRules.ResolveDirection(
                DdVec3.Zero,
                new DdVec3(5f, 0f, 5f),
                hasAttacker: true,
                attackerPosition: new DdVec3(5f, 0f, 5f),
                viewForward: new DdVec3(1f, 0f, 0f));

            Assert.Equal(-1f, dir.X, 5);
            Assert.Equal(0f, dir.Z, 5);
        }

        [Fact]
        public void ResolveDirection_NoAttacker_UsesViewReverse()
        {
            DdVec3 dir = BlinkOnHitRules.ResolveDirection(
                DdVec3.Zero,
                new DdVec3(0f, 0f, 0f),
                hasAttacker: false,
                attackerPosition: DdVec3.Zero,
                viewForward: new DdVec3(0f, 0f, 1f));

            Assert.Equal(0f, dir.X, 5);
            Assert.Equal(-1f, dir.Z, 5);
        }

        [Fact]
        public void ResolveDirection_AllDegenerate_ReturnsForwardFallback_NotZero()
        {
            // 零向量 = 原地不动 = 「闪了但没动」，比朝一个确定方向闪更糟 ⇒ 兜底必须是单位向量
            DdVec3 dir = BlinkOnHitRules.ResolveDirection(
                DdVec3.Zero,
                DdVec3.Zero,
                hasAttacker: false,
                attackerPosition: DdVec3.Zero,
                viewForward: DdVec3.Zero);

            Assert.False(dir.IsZero);
            Assert.Equal(1f, dir.LengthHorizontal, 5);
        }

        [Fact]
        public void ResolveDirection_NonFiniteInput_IsIgnored()
        {
            // NaN 输入绝不能漏进 transform 写入（那会让玩家坐标变成 NaN 并再也不会恢复）
            DdVec3 dir = BlinkOnHitRules.ResolveDirection(
                new DdVec3(float.NaN, 0f, 1f),
                new DdVec3(0f, 0f, 0f),
                hasAttacker: true,
                attackerPosition: new DdVec3(0f, 0f, -5f),
                viewForward: new DdVec3(1f, 0f, 0f));

            Assert.False(float.IsNaN(dir.X));
            Assert.False(float.IsNaN(dir.Z));
            Assert.Equal(1f, dir.Z, 5);           // 用攻击者反方向（不是 NaN 输入）
        }

        // ============================================================================================
        // 二、距离与穿怪边界（键缺省/脏值/越界）
        // ============================================================================================

        [Theory]
        [InlineData(false, 0f, 4f)]        // 未声明 ⇒ 缺省 4
        [InlineData(false, 99f, 4f)]       // 未声明时 raw 无意义
        [InlineData(true, 6f, 6f)]         // 合法值原样
        [InlineData(true, 0.5f, 0.5f)]     // 下界（闭）
        [InlineData(true, 15f, 15f)]       // 上界（闭）
        [InlineData(true, 0.1f, 0.5f)]     // 越下界 ⇒ 钳到 0.5（语法层已硬拒；此处兜旧定义）
        [InlineData(true, 40f, 15f)]       // 越上界 ⇒ 钳到 15
        [InlineData(true, 0f, 4f)]         // 0 = 脏值 ⇒ 回落缺省（不是「原地闪」）
        [InlineData(true, -3f, 4f)]        // 负值 ⇒ 缺省
        public void EffectiveDistance_DefaultsAndClamps(bool has, float raw, float expected)
        {
            Assert.Equal(expected, BlinkOnHitRules.EffectiveDistance(has, raw), 4);
        }

        [Fact]
        public void EffectiveDistance_NonFiniteFallsBackToDefault()
        {
            Assert.Equal(BlinkOnHitRules.DefaultBlinkDistanceMeters, BlinkOnHitRules.EffectiveDistance(true, float.NaN), 4);
            Assert.Equal(BlinkOnHitRules.DefaultBlinkDistanceMeters, BlinkOnHitRules.EffectiveDistance(true, float.PositiveInfinity), 4);
            Assert.Equal(BlinkOnHitRules.DefaultBlinkDistanceMeters, BlinkOnHitRules.EffectiveDistance(true, float.NegativeInfinity), 4);
        }

        [Theory]
        [InlineData(false, 0f, true)]      // 未声明 ⇒ 可穿怪（G2 缺省）
        [InlineData(true, 1f, true)]
        [InlineData(true, 0f, false)]
        [InlineData(true, float.NaN, true)] // 脏值 ⇒ 缺省（可穿怪）
        public void EffectivePierce_DefaultsToTrue(bool has, float raw, bool expected)
        {
            Assert.Equal(expected, BlinkOnHitRules.EffectivePierce(has, raw));
        }

        // ============================================================================================
        // 三、G4 门（空中 / 水里 / 船上 / 骑乘 ⇒ 只免疫不闪）
        // ============================================================================================

        [Theory]
        [InlineData(true, false, false, false, true)]     // 站在干地上 ⇒ 可闪
        [InlineData(false, false, false, false, false)]   // 空中（起跳/坠落/被击飞）
        [InlineData(false, true, false, false, false)]    // 水里
        [InlineData(true, false, true, false, false)]     // 船上
        [InlineData(true, false, false, true, false)]     // 骑乘
        public void CanBlink_OnlyOnDryGround(bool onGround, bool swimming, bool onShip, bool riding, bool expected)
        {
            Assert.Equal(expected, BlinkOnHitRules.CanBlink(onGround, swimming, onShip, riding));
            Assert.Equal(!expected, BlinkOnHitRules.BlinkBlockReason(onGround, swimming, onShip, riding) != null);
        }

        [Fact]
        public void BlinkBlockReason_NamesTheStateForTheLog()
        {
            Assert.Null(BlinkOnHitRules.BlinkBlockReason(true, false, false, false));
            Assert.Equal("空中", BlinkOnHitRules.BlinkBlockReason(false, false, false, false));
            Assert.Equal("水里", BlinkOnHitRules.BlinkBlockReason(false, true, false, false));
            Assert.Equal("船上", BlinkOnHitRules.BlinkBlockReason(true, false, true, false));
            Assert.Equal("骑乘", BlinkOnHitRules.BlinkBlockReason(true, false, false, true));
        }

        /// <summary>
        /// 顺序即判据：游泳时 <c>IsOnGround()</c> 恒 false，若先判「空中」日志就会误报成「人在空中」，
        /// 排查时会把玩家引到完全错误的方向（水里闪不动 vs 空中闪不动，成因不同）。
        /// </summary>
        [Fact]
        public void BlinkBlockReason_PrefersWaterOverAir()
        {
            Assert.Equal("水里", BlinkOnHitRules.BlinkBlockReason(false, true, false, false));
        }

        // ============================================================================================
        // 四、常量自洽（左右边界与缺省的关系是「钳制函数」的前提）
        // ============================================================================================

        [Fact]
        public void Constants_AreSelfConsistent()
        {
            Assert.True(BlinkOnHitRules.MinBlinkDistanceMeters > 0f);
            Assert.True(BlinkOnHitRules.MaxBlinkDistanceMeters > BlinkOnHitRules.MinBlinkDistanceMeters);
            Assert.InRange(BlinkOnHitRules.DefaultBlinkDistanceMeters,
                BlinkOnHitRules.MinBlinkDistanceMeters, BlinkOnHitRules.MaxBlinkDistanceMeters);

            // G2 的 0.15 秒（写成常量而不是散落字面量：端内标准就按这个数验「第二下不掉血」）
            Assert.Equal(0.15f, BlinkOnHitRules.BlinkInvulnerableSeconds, 5);

            // 键名/Buff 词名是 wire 契约（改了就是换包边界），此处钉死字面值
            Assert.Equal("hit_immune", BlinkOnHitRules.HitImmuneWireName);
            Assert.Equal("blink_distance", BlinkOnHitRules.BlinkDistanceKey);
            Assert.Equal("blink_pierce", BlinkOnHitRules.BlinkPierceKey);
        }

        // ============================================================================================
        // 五、宿主接线锁（只有宿主能证明的几件事）
        // ============================================================================================

        /// <summary>
        /// 闪烁的三件副作用必须全部走既有单源：短无敌 → <c>TraversalRuntime.SetTravelInvulnerable</c>（0.15s 常量）、
        /// 位移 → <c>SkillDashSweep.MoveCharacterSafely</c>、摔伤基准 → <c>CharacterAirAltitude.PinToCurrentHeight</c>。
        /// 任何一条自建实现（自己写 transform / 自己塞 SE_Shield）都会与既有四路位移语义分叉。
        /// </summary>
        [Fact]
        public void SourceLock_BlinkReusesTheExistingMovementPrimitives()
        {
            string blink = ReadSource("src", "BlinkOnHitRuntime.cs");

            Assert.Contains("TraversalRuntime.SetTravelInvulnerable(player, BlinkOnHitRules.BlinkInvulnerableSeconds)", blink);
            Assert.Contains("SkillDashSweep.MoveCharacterSafely(player, end)", blink);
            Assert.Contains("CharacterAirAltitude.PinToCurrentHeight(player)", blink);

            // G4 门的判据必须走 Core 单源（禁在宿主手写四态 if 链）
            Assert.Contains("BlinkOnHitRules.BlinkBlockReason(", blink);

            // 试放抑制态不动本体（与所有写本体状态的运行时同一条纪律）
            Assert.Contains("ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(player))", blink);

            // 不得另造无敌机制（SE_Shield / SetGodMode 之类）
            Assert.DoesNotContain("SE_Shield", blink);
            Assert.DoesNotContain("SetGodMode", blink);
        }

        /// <summary>登记口必须由执行器在 `stat=hit_immune` 落账之后调用（否则规格永远不存在 ⇒ 只免疫不闪）。</summary>
        [Fact]
        public void SourceLock_ExecutorRegistersTheProfileOnlyForHitImmune()
        {
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Contains("RegisterBlinkProfile(ctx, ally, p.BuffStat, appliedKey, blink, allyDur, now)", executor);
            Assert.Contains("RegisterBlinkProfile(ctx, ally, p.BuffStat2, appliedKey2, blink, allyDur, now)", executor);
            // 判据单源：只有 hit_immune 才登记（别的 stat 不许带闪烁）
            Assert.Contains("if (stat != StatusStat.HitImmune) return;", executor);
            // 只对本机本体（队友免伤层闪不了：闪烁只写本机 transform，跨端归 13 单）
            Assert.Contains("if (ally != ctx.Caster) return;", executor);
        }

        /// <summary>
        /// 免伤层的「会不会闪」必须在管道调用之前读（事后条目可能已被用尽而移除），
        /// 且闪烁调用点全仓恰好 1 处（第二处 = 第二套触发条件）。
        /// </summary>
        [Fact]
        public void SourceLock_SingleBlinkCallSite()
        {
            string src = "BlinkOnHitRuntime.TryBlink(";
            int hits = 0;
            foreach (string file in SourceFiles())
            {
                hits += CountOf(File.ReadAllText(file), src);
            }
            Assert.Equal(1, hits);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static System.Collections.Generic.IEnumerable<string> SourceFiles()
        {
            string src = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                if (file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
                yield return file;
            }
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
