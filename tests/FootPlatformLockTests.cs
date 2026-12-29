using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C 波 · S6 · C6（脚下平台）**宿主面源码锁**（规格 §6.6 的 ①–④）。
    ///
    /// <para>为什么必须锁：平台的高风险点全在 <c>src/*.cs</c>（宿主），tests 不引用宿主工程 ⇒
    /// 只能用文本断言钉住。**「队友踩不到」正是靠「零 ZNetView / 零联网 prefab」保证的** ——
    /// 谁给板加了联网组件，板就会变成联网实体，别的客户端就能站上来，规格 §6.4 的联机口径立刻被破。</para>
    /// </summary>
    public sealed class FootPlatformLockTests
    {
        // ============================================================================================
        // 一、纯本地硬锁（变异靶：给板加联网组件 = 队友可踩）
        // ============================================================================================

        /// <summary>
        /// 锁①：平台宿主文件里**不得出现**任何联网/持久化组件或联网 prefab 出生路径
        /// （ZNetView / ZDO / Destructible / ZNetScene.SpawnPrefab）。计数 0（只看代码行，注释不算）。
        /// </summary>
        [Fact]
        public void SourceLock01_PlatformGoIsStrictlyLocal()
        {
            string text = ReadSource("src", "FootPlatformRuntime.cs");
            // 每行代码（非注释）都不得含联网/持久化组件或联网 prefab 出生路径（子串锁，不是集合相等）
            foreach (string line in CodeLines(text))
            {
                Assert.DoesNotContain("ZNetView", line, StringComparison.Ordinal);
                Assert.DoesNotContain("ZDO", line, StringComparison.Ordinal);
                Assert.DoesNotContain("Destructible", line, StringComparison.Ordinal);
                Assert.DoesNotContain("SpawnPrefab", line, StringComparison.Ordinal);
            }
            // 板本体必须是自建 GameObject（CreatePrimitive），不是从 ZNetScene 借 prefab
            Assert.Contains("CreatePrimitive", text, StringComparison.Ordinal);
        }

        /// <summary>锁①-b：层选型必须从 piece 起（地面接触层族，BoneWallRuntime.ResolveWallLayer 同一族）。</summary>
        [Fact]
        public void SourceLock01b_PlateUsesPieceLayerFamily()
        {
            string text = ReadSource("src", "FootPlatformRuntime.cs");
            Assert.Contains("NameToLayer(\"piece\")", text, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 二、存活判定单源
        // ============================================================================================

        /// <summary>锁②：板自毁判定 `SkillToggleRuntime.IsActive(` 在平台宿主文件代码行恰 1 处（规格 §6.3-5 单源）。</summary>
        [Fact]
        public void SourceLock02_IsActiveIsTheSingleAliveCheck()
        {
            string text = ReadSource("src", "FootPlatformRuntime.cs");
            int n = 0;
            foreach (string line in CodeLines(text))
            {
                n += CountOf(line, "SkillToggleRuntime.IsActive(");
            }
            Assert.Equal(1, n);
        }

        // ============================================================================================
        // 三、清场与注册（规格 §0.3-7 清单 ③④）
        // ============================================================================================

        /// <summary>锁③：`ResetOnExitWorld` 内必须含 `FootPlatformRuntime.ClearAll()`（本地 GameObject 不随场景卸载，防残影）。</summary>
        [Fact]
        public void SourceLock03_ResetOnExitWorldClearsPlatforms()
        {
            string text = ReadSource("src", "SkillSpecialHooks.cs");
            Assert.Contains("FootPlatformRuntime.ClearAll()", text, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁④：`RegisterSpecialHandler(SkillSpecialHandler.FootPlatform` 全仓恰 1 处，
        /// 且注册日志点名 foot_platform（漏注册 = 施放零报错零效果，规格 §0.3-7 ②③）。
        /// <para>D 波 S1 起日志口径由 9 变 10（新增 craft_workshop）——本锁守的是「日志必须点到自己」，
        /// 数量随 handler 词表走 <see cref="SkillV2Enums.SpecialHandlerNames"/>.Count。</para>
        /// </summary>
        [Fact]
        public void SourceLock04_HandlerRegisteredExactlyOnce_AndLogNamesIt()
        {
            var sites = new List<string>();
            foreach (string file in SourceFiles())
            {
                string text = File.ReadAllText(file).Replace("\r\n", "\n");
                string[] lines = text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].IndexOf("RegisterSpecialHandler(SkillSpecialHandler.FootPlatform", StringComparison.Ordinal) >= 0)
                    {
                        sites.Add(Name(file) + ":" + (i + 1));
                    }
                }
            }

            Assert.True(sites.Count == 1, "FootPlatform 注册必须恰好 1 处，实际：" + string.Join(" / ", sites));

            string hooks = ReadSource("src", "SkillSpecialHooks.cs");
            Assert.Contains("registered " + SkillV2Enums.SpecialHandlerNames.Count + " M2 special handlers", hooks, StringComparison.Ordinal);
            Assert.Contains("foot_platform", hooks, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 四、每帧 ticker 挂点
        // ============================================================================================

        /// <summary>锁⑤：`FootPlatformRuntime.Tick(` 在 DouluoDalu.cs 恰 1 处（兜底 tick 挂点）。</summary>
        [Fact]
        public void SourceLock05_TickHookedExactlyOnce()
        {
            string text = ReadSource("src", "DouluoDalu.cs");
            Assert.Equal(1, CountOf(text, "FootPlatformRuntime.Tick("));
        }

        /// <summary>锁⑥：小环视觉间隔常量 = 0.5s（规格 §6.3-4；被 cfg 关时板本体照常工作）。</summary>
        [Fact]
        public void RingConstants_MatchSpec()
        {
            Assert.Equal(0.5f, FootPlatformRules.RingIntervalSeconds, 4);
            Assert.True(FootPlatformRules.RingDurationSeconds < FootPlatformRules.RingIntervalSeconds,
                "小环存活必须小于间隔，否则两圈叠着看不清");
        }

        // ============================================================================================
        // 五、几何换算：板底锚点 → 碰撞盒中心必须走 Core 单源（bug-footplatform 回归锁）
        // ============================================================================================

        /// <summary>
        /// 锁⑦：宿主两处（FixedUpdate 每帧重锚 / Spawn 初值）都必须经 `FootPlatformRules.PlateCenterY(` 把
        /// 「板底锚点」换成「Cube 中心」。Cube 的 BoxCollider 以 transform 为中心，直接把 anchorY 写进
        /// transform.position.y 会让真实顶面低半个板厚，逐帧重锚又把缝重置 ⇒ 人永远踩不到板。
        /// </summary>
        [Fact]
        public void SourceLock07_PlateCenterYComesFromCoreSingleSource()
        {
            string text = ReadSource("src", "FootPlatformRuntime.cs");
            string code = StripLineComments(text);

            // 恰 2 处：FixedUpdate（每帧写 transform.y）+ Spawn（首帧初值）
            Assert.Equal(2, CountOf(code, "FootPlatformRules.PlateCenterY("));
            // 旧错误写法绝迹（板底裸值进 transform.position.y）
            Assert.DoesNotContain("new Vector3(targetX, anchorY, targetZ)", code, StringComparison.Ordinal);
            // FixedUpdate：centerY 由 Core 单源从 anchorY 换算，transform.position.y 写的是 centerY
            Assert.Contains("float centerY = FootPlatformRules.PlateCenterY(anchorY, _spec.Thickness);", code, StringComparison.Ordinal);
            Assert.Contains("transform.position = new Vector3(targetX, centerY, targetZ);", code, StringComparison.Ordinal);
            // Spawn：初值 = 脚底 − 钳后板厚（air 锚点）→ Core 换中心；不再直接把 caster 位置当中心
            Assert.Contains("float spawnAnchorY = spawnPos.y - spawnThickness;", code, StringComparison.Ordinal);
            Assert.Contains("FootPlatformRules.PlateCenterY(spawnAnchorY, spawnThickness)", code, StringComparison.Ordinal);
            Assert.DoesNotContain("go.transform.position = caster.transform.position;", code, StringComparison.Ordinal);

            // 边界锁（尘拍板不混批）：让位门的 plateTop 仍是「板底 + 板厚」语义，本轮不得顺手改成中心口径
            Assert.Contains("float plateTop = anchorY + _spec.Thickness;", code, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 六、静水面读法 + 施放抬升（bug-footplatform-water 回归锁）
        // ============================================================================================

        /// <summary>
        /// 锁⑧：取水面必须用「静面」读法 —— `Floating.GetWaterLevel` 填出来的 `WaterVolume` 基准面
        /// （`vol.transform.position.y + vol.m_surfaceOffset`）经 Core `ResolveStaticWaterLevel`；
        /// 旧写法（把带浪的 `Floating.GetLiquidLevel(pos + up*0.1f, 0f)` 返回值直接当 water 锚点）绝迹。
        /// <para>为什么：原版 `CalcWave` 只把 `waveFactor` 乘到 4 组小浪，6 组大浪仍乘 ≈ 1 ⇒ 传 0 不等于静水面，
        /// 板会随大浪上下漂。`GetLiquidLevel` 只保留为「无 WaterVolume（焦油/无水）」的回落分支一处。</para>
        /// </summary>
        [Fact]
        public void SourceLock08_WaterSurfaceUsesStaticWaterVolumeBase()
        {
            string text = ReadSource("src", "FootPlatformRuntime.cs");
            string code = StripLineComments(text);

            Assert.Equal(1, CountOf(code, "Floating.GetWaterLevel("));
            Assert.Equal(1, CountOf(code, "vol.transform.position.y"));
            Assert.Equal(1, CountOf(code, "vol.m_surfaceOffset"));
            // 2 处：命中 WaterVolume（true）/ 回落分支（false）
            Assert.Equal(2, CountOf(code, "FootPlatformRules.ResolveStaticWaterLevel("));
            // 旧写法绝迹（锚点不再直接用带浪的 GetLiquidLevel 返回值）
            Assert.DoesNotContain("Floating.GetLiquidLevel(pos + Vector3.up * 0.1f, 0f)", code, StringComparison.Ordinal);
            // GetLiquidLevel 只剩 helper 的回落分支一处
            Assert.Equal(1, CountOf(code, "Floating.GetLiquidLevel("));
            // FixedUpdate 锚点输入改走静水面 helper（恰 1 处调用 + 恰 1 处声明）
            Assert.Contains("float liquid = ResolveStaticWaterLevelY(pos + Vector3.up * 0.1f);", code, StringComparison.Ordinal);
            // GetWaterLevel 的返回值带全浪：不得把它赋给任何变量（只取 ref vol）
            Assert.DoesNotContain("= Floating.GetWaterLevel(", code, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁⑨：施放瞬间抬到板顶（尘拍板「释放后浮上水面」）必须走 Core 判据 + 仓内共享位移 API；
        /// 禁原版传送（有冷却门/2s 延迟/回滚弹窗）、禁反射游泳计时器；顺序为先抬人再 Spawn。
        /// </summary>
        [Fact]
        public void SourceLock09_LiftOntoPlate_UsesSharedMoves_AndNeverTeleports()
        {
            string text = ReadSource("src", "FootPlatformRuntime.cs");
            string code = StripLineComments(text);

            Assert.Equal(1, CountOf(code, "FootPlatformRules.ShouldLiftOntoPlate("));
            Assert.Equal(1, CountOf(code, "SkillDashSweep.MoveCharacterSafely("));
            // 2 处：① 水上模式抬人后钉一次（TryLiftOntoWaterPlate，caster）；② 坠落缓冲 Active 帧每帧钉
            // （TickFallCushion，player；truebody-words-fallcushion 任务 B 新增，受 ShouldPin 门控与逐处上下文锁，
            // 见 FootPlatformFallCushionLockTests）。原锁「恰 1 处」按新口径同步为 2 处 + 两个调用点各自锁死（更严）。
            Assert.Equal(2, CountOf(code, "CharacterAirAltitude.PinToCurrentHeight("));
            Assert.Equal(1, CountOf(code, "CharacterAirAltitude.PinToCurrentHeight(caster);"));
            Assert.Equal(1, CountOf(code, "CharacterAirAltitude.PinToCurrentHeight(player);"));
            // 板顶口径走 Core 既有单源（不另写一份厚度/锚点）
            Assert.Contains("FootPlatformRules.PlateTopY(anchorY, spec.Thickness)", code, StringComparison.Ordinal);
            // 只改 y：dest 的 x/z 用原 pos
            Assert.Contains("new Vector3(pos.x, plateTop, pos.z)", code, StringComparison.Ordinal);
            // 禁原版传送与游泳计时器反射（全文含注释）
            Assert.DoesNotContain("TeleportTo", text, StringComparison.Ordinal);
            Assert.DoesNotContain("m_swimTimer", text, StringComparison.Ordinal);
            // 顺序：先抬人再建板（Spawn 的初值锚点 = 脚底 − 板厚 ⇒ 抬后首帧板已在终位）
            int lift = code.IndexOf("TryLiftOntoWaterPlate(caster, spec);", StringComparison.Ordinal);
            int spawn = code.IndexOf("FootPlatformPlate.Spawn(caster, ownerId, ctx.Plan.SkillId, spec)", StringComparison.Ordinal);
            Assert.True(lift >= 0 && spawn >= 0 && lift < spawn, "抬人必须在 Spawn 之前");
            // 守卫：只抬本地玩家，死亡/传送/附着/坐姿不动
            Assert.Contains("caster != Player.m_localPlayer", code, StringComparison.Ordinal);
            Assert.Contains("caster.IsDead() || caster.IsTeleporting() || caster.IsAttached() || caster.IsSitting()", code, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        /// <summary>代码行（注释整行剔除；行内注释不剔除——锁的是调用点，不锁文案）。</summary>
        private static IEnumerable<string> CodeLines(string text)
        {
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].TrimStart();
                if (t.StartsWith("//", StringComparison.Ordinal)) continue;
                yield return lines[i];
            }
        }

        /// <summary>整行注释剔除（源码锁用；行内注释不剥——锁的是代码调用点）。</summary>
        private static string StripLineComments(string text)
        {
            var sb = new System.Text.StringBuilder();
            foreach (string line in CodeLines(text))
            {
                sb.Append(line);
                sb.Append('\n');
            }
            return sb.ToString();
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

        private static string Name(string path)
        {
            return Path.GetFileName(path);
        }

        private static IEnumerable<string> SourceFiles()
        {
            string root = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                if (file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
                yield return file;
            }
        }
    }
}
