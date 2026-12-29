using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 脚下平台「消失后坠落缓冲」**宿主面源码锁**（truebody-words-fallcushion 任务 B，尘拍板）：
    /// 板因开关关闭/到期/断魂等「消失」时给施法者挂缓冲；重施放（拆旧板+建新板）不算消失；
    /// 退世界清场不挂缓冲；每帧驱动只在 Armed/Active 的 owner 上干活；只在 Active（空中）钉摔伤基准，
    /// 且必须走 <c>CharacterAirAltitude.PinToCurrentHeight</c>（禁自反射 m_maxAirAltitude）。
    ///
    /// <para>状态机本身（Idle/Armed/Active 迁移）在 <see cref="FallCushionRulesTests"/>。</para>
    /// </summary>
    public sealed class FootPlatformFallCushionLockTests
    {
        // ============================================================================================
        // 一、挂载时机：只在「板真的消失」时（NotifyDestroyed 的 current == plate 分支）
        // ============================================================================================

        [Fact]
        public void SourceLock01_ArmOnlyWhenPlateReallyVanishes()
        {
            string code = StripLineComments(ReadSource("src", "FootPlatformRuntime.cs"));
            string notify = SourceLockKit.ExtractMethodBody(code,
                "public static void NotifyDestroyed(int ownerId, FootPlatformPlate plate)");

            int guardAt = notify.IndexOf("if (s_active.TryGetValue(ownerId, out current) && current == plate)",
                StringComparison.Ordinal);
            int armAt = notify.IndexOf("ArmFallCushion(ownerId, plate);", StringComparison.Ordinal);
            Assert.True(guardAt >= 0, "NotifyDestroyed 缺「注册表里正是这块板」守卫（current == plate）");
            Assert.True(armAt > guardAt, "ArmFallCushion 必须在移除注册表之后调用");
            Assert.True(SourceLockKit.IsInsideBracedBlock(notify, guardAt, armAt),
                "ArmFallCushion 必须落在 current == plate 守卫花括号内（板被新板替换时不得挂缓冲）");
            // 全文件唯一挂载点（唯一调用 + 唯一 FallCushionRules.Arm()）
            Assert.Equal(1, CountOf(code, "ArmFallCushion(ownerId, plate);"));
            Assert.Equal(1, CountOf(code, "FallCushionRules.Arm()"));

            // 开关关闭/到期/断魂 ⇒ FixedUpdate 自毁那条链仍先回摘注册表再销毁（挂载才会发生）
            string fixedUpdate = SourceLockKit.ExtractMethodBody(code, "private void FixedUpdate()");
            int activeCheck = fixedUpdate.IndexOf("if (!SkillToggleRuntime.IsActive(_ownerId, _skillId))",
                StringComparison.Ordinal);
            Assert.True(activeCheck >= 0, "FixedUpdate 缺开关活性门（SkillToggleRuntime.IsActive）");
            int notifyAt = fixedUpdate.IndexOf("FootPlatformRuntime.NotifyDestroyed(_ownerId, this);", activeCheck,
                StringComparison.Ordinal);
            int destroyAt = fixedUpdate.IndexOf("UnityEngine.Object.Destroy(gameObject);", activeCheck,
                StringComparison.Ordinal);
            Assert.True(notifyAt > activeCheck && destroyAt > notifyAt,
                "自毁链必须是：IsActive 假 → NotifyDestroyed（挂缓冲）→ Destroy");
        }

        [Fact]
        public void SourceLock02_ArmRequiresLiveCaster_AndWritesArmedState()
        {
            string code = StripLineComments(ReadSource("src", "FootPlatformRuntime.cs"));
            string armFn = SourceLockKit.ExtractMethodBody(code,
                "private static void ArmFallCushion(int ownerId, FootPlatformPlate plate)");
            Assert.Contains("if (plate == null) return;", armFn);
            Assert.Contains("Player caster = plate.CasterRef;", armFn);
            Assert.Contains("if (caster == null) return;", armFn);
            Assert.Contains("s_fallCushion[ownerId] = FallCushionRules.Arm();", armFn);
            Assert.Equal(1, CountOf(armFn, "s_fallCushion[ownerId] ="));
        }

        // ============================================================================================
        // 二、重施放取消 / 退世界清空
        // ============================================================================================

        [Fact]
        public void SourceLock03_RecastCancelsCushion_AndRemovePathNeverArms()
        {
            string code = StripLineComments(ReadSource("src", "FootPlatformRuntime.cs"));

            // Handle：建新板成功 ⇒ 取消该 owner 残留缓冲（重施放不是平台消失）
            string handle = SourceLockKit.ExtractMethodBody(code, "public static bool Handle(SkillExecutionContext ctx)");
            int spawnGuard = handle.IndexOf("if (plate != null)", StringComparison.Ordinal);
            int cancelAt = handle.IndexOf("s_fallCushion.Remove(ownerId);", StringComparison.Ordinal);
            Assert.True(spawnGuard >= 0 && cancelAt > spawnGuard, "Handle 必须在 Spawn 成功（plate != null）后取消缓冲");
            Assert.True(SourceLockKit.IsInsideBracedBlock(handle, spawnGuard, cancelAt),
                "取消缓冲必须落在 plate != null 块内（Spawn 失败不得误清）");
            // 拆旧板的 Remove() 绝不能自己挂缓冲（否则每次重施放都会挂）
            string remove = SourceLockKit.ExtractMethodBody(code, "private static void Remove(int ownerId)");
            Assert.DoesNotContain("FallCushion", remove);
            Assert.DoesNotContain("ArmFallCushion", remove);

            // Tick 侧兜底：板还在（新板已接管）⇒ 取消缓冲
            string tickFn = SourceLockKit.ExtractMethodBody(code,
                "private static void TickFallCushion(Player player, int ownerId)");
            int aliveCheck = tickFn.IndexOf("if (s_active.ContainsKey(ownerId))", StringComparison.Ordinal);
            Assert.True(aliveCheck >= 0, "TickFallCushion 必须在板仍在时取消缓冲（防一次重施放留下永久缓冲态）");
            Assert.Contains("if (s_active.ContainsKey(ownerId)) { s_fallCushion.Remove(ownerId); return; }", tickFn);
        }

        [Fact]
        public void SourceLock04_ClearAllClearsCushion_AndNeverArms()
        {
            string code = StripLineComments(ReadSource("src", "FootPlatformRuntime.cs"));
            string clearAll = SourceLockKit.ExtractMethodBody(code, "public static void ClearAll()");
            Assert.Contains("s_fallCushion.Clear();", clearAll);
            Assert.DoesNotContain("ArmFallCushion", clearAll);
            // 顺序：先 Destroy 全部板 → 清空注册表 → 清空缓冲。
            // 注册表同步清空 ⇒ Destroy 延后到帧末触发的 OnDestroy 回摘 TryGetValue 落空 ⇒ 退世界不挂缓冲。
            int destroyAt = clearAll.IndexOf("UnityEngine.Object.Destroy(kv.Value.gameObject);", StringComparison.Ordinal);
            int clearActive = clearAll.IndexOf("s_active.Clear();", StringComparison.Ordinal);
            int clearCushion = clearAll.IndexOf("s_fallCushion.Clear();", StringComparison.Ordinal);
            Assert.True(destroyAt >= 0 && clearActive > destroyAt && clearCushion > clearActive,
                "ClearAll 顺序必须是 Destroy → s_active.Clear() → s_fallCushion.Clear()");
        }

        // ============================================================================================
        // 三、每帧驱动：Tick 接线 + 判据取原版 + 只在 Active 钉
        // ============================================================================================

        [Fact]
        public void SourceLock05_TickDrivesCushionOnce_AfterDanglingCleanup()
        {
            string code = StripLineComments(ReadSource("src", "FootPlatformRuntime.cs"));
            string tick = SourceLockKit.ExtractMethodBody(code, "public static void Tick(Player player, SoulState soul)");
            Assert.Equal(1, CountOf(code, "TickFallCushion(player, ownerId);"));
            int plateCleanup = tick.IndexOf("s_active.Remove(ownerId);", StringComparison.Ordinal);
            int driveAt = tick.IndexOf("TickFallCushion(player, ownerId);", StringComparison.Ordinal);
            Assert.True(plateCleanup >= 0 && driveAt > plateCleanup,
                "TickFallCushion 必须在悬空板清理之后调（同一帧清掉悬空条目再驱动）");
        }

        [Fact]
        public void SourceLock06_CushionUsesVanillaJudgementsInOrder_AndEarlyExitsWhenIdle()
        {
            string code = StripLineComments(ReadSource("src", "FootPlatformRuntime.cs"));
            string fn = SourceLockKit.ExtractMethodBody(code,
                "private static void TickFallCushion(Player player, int ownerId)");

            // 常态零开销：字典没条目即早退（在 Step 之前）
            int lookupAt = fn.IndexOf("if (!s_fallCushion.TryGetValue(ownerId, out state)) return;", StringComparison.Ordinal);
            int stepAt = fn.IndexOf("FallCushionRules.Step(", StringComparison.Ordinal);
            Assert.True(lookupAt >= 0 && stepAt > lookupAt, "TickFallCushion 必须先字典查表早退（Only armed/active 才干活）");

            // 状态机单源 = Core FallCushionRules.Step；判据一律传原版角色事实（不写第二套地面判定）
            Assert.Equal(1, CountOf(code, "FallCushionRules.Step("));
            Assert.Contains("FallCushionRules.Step(state, Time.deltaTime,", fn);
            Assert.Contains("player.IsDead(), player.IsAttached(), player.IsTeleporting(),", fn);
            Assert.Contains("player.IsOnGround(), player.InLiquid(), player.IsSwimming());", fn);
            Assert.Equal(1, CountOf(fn, "IsOnGround()"));
            Assert.Equal(1, CountOf(fn, "IsSwimming()"));
            Assert.Equal(1, CountOf(fn, "InLiquid()"));
            // 解除判定单源在 Core（宿主只读 IsEngaged）
            Assert.Contains("if (!FallCushionRules.IsEngaged(next.Phase))", fn);
            Assert.Contains("s_fallCushion.Remove(ownerId);", fn);
        }

        [Fact]
        public void SourceLock07_PinOnlyInActive_ThroughSharedApi_NeverSelfReflects()
        {
            string text = ReadSource("src", "FootPlatformRuntime.cs");
            string code = StripLineComments(text);
            string fn = SourceLockKit.ExtractMethodBody(code,
                "private static void TickFallCushion(Player player, int ownerId)");

            // 只在 ShouldPin（= Core 的 phase == Active）门控下钉一帧 —— 禁每帧无条件 pin
            Assert.Contains("if (FallCushionRules.ShouldPin(next.Phase)) CharacterAirAltitude.PinToCurrentHeight(player);", fn);
            Assert.Equal(1, CountOf(fn, "CharacterAirAltitude.PinToCurrentHeight("));
            // 全文件 2 处：① 水上模式抬人（caster）；② 坠落缓冲（player）——不得再多
            Assert.Equal(2, CountOf(code, "CharacterAirAltitude.PinToCurrentHeight("));
            Assert.Equal(1, CountOf(code, "CharacterAirAltitude.PinToCurrentHeight(player);"));

            // 禁自反射 m_maxAirAltitude（共享口 CharacterAirAltitude 是唯一写入方）
            Assert.DoesNotContain("m_maxAirAltitude", text, StringComparison.Ordinal);
            Assert.DoesNotContain("BindingFlags", code, StringComparison.Ordinal);
            Assert.DoesNotContain("GetField(", code, StringComparison.Ordinal);
            Assert.DoesNotContain("SetValue(", code, StringComparison.Ordinal);
            // 也不得自己写第二份「空中高度」反射
            Assert.DoesNotContain("AirAltitude.Field", code, StringComparison.Ordinal);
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

        private static string StripLineComments(string text)
        {
            var sb = new System.Text.StringBuilder();
            foreach (string line in text.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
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
    }
}
