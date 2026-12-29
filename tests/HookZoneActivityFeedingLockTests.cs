using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4c-3 ②：**域生命周期喂入账本**（A9 / A-new-2 方案 a / B-new-5 / 缺口①乙案）宿主面源码锁 + 数据事实锁。
    ///
    /// tests 只引用 Core，宿主（DdPersistentZone / 四个钩子 runtime / DouluoDalu.Update）进不了 xUnit 进程，
    /// 所以「判别方式 / 喂入点 / 泵点顺序 / 只扣 Hook 源」只能靠文本断言钉住。锚点一律用方法名 + 字面量。
    ///
    /// 锁面：
    ///   L1 域生成按 `toggle_origin` 判别喂入（44 行里的 35 条 Spawn 行）；原 16 非 toggle zone 行不喂；
    ///   L2 域结束（到期/手动关/RecallOwnedBy/owner 死亡/场景卸载）带 Token 退条目 + 清理链口；
    ///   L3 9 条独占钩子行由四个 runtime 在落地后喂入（共 4 处调用点）；
    ///   L4 钩子喂入必须按标记键判别（valheim_world_hook 另有 7 非 toggle 行共用）；
    ///   L5 小 ticker 泵点位置（TickToggles 之后、两个自毁门之前）；
    ///   L6 小 ticker 只扣 Source=Hook（域条目归 DdPersistentZone，防双扣/双到期）；
    ///   L7 小 ticker 带 SoulId 安全网 + owner 死亡门；
    ///   L8 数据事实：钩子行 16 条里恰 9 条带标记；zone 行 57 条里恰 44 条带标记。
    /// </summary>
    public sealed class HookZoneActivityFeedingLockTests
    {
        private const string ComponentsFile = "src/SkillPrimitiveComponents.cs";
        private const string SystemFile = "src/SkillSystem.cs";
        private const string PluginFile = "src/DouluoDalu.cs";

        // ============================================================================================
        // L1 / L2：域生成与结束
        // ============================================================================================

        /// <summary>L1：DdPersistentZone.Init 只在 `toggle_origin` 标记为真时喂域活性账本（Source=Zone）。</summary>
        [Fact]
        public void Lock01_ZoneSpawnFeedsByToggleOriginMarker()
        {
            string body = ZoneClassSource();
            body = SourceLockKit.ExtractMethodBody(body, "private void Init(");
            Assert.Contains("ctx.Plan.Delivery.ToggleOrigin", body, StringComparison.Ordinal);
            Assert.Contains("SkillZoneActivityRuntime.Enter(", body, StringComparison.Ordinal);
            Assert.Contains("SkillZoneActivitySource.Zone", body, StringComparison.Ordinal);
            Assert.Contains("GetInstanceID()", body, StringComparison.Ordinal);   // Token = 实体身份
        }

        /// <summary>
        /// L2：OnDestroy 带 Token 退条目，**清理链必须在 `if (Exit(...))` 的花括号块内**
        /// （退世界/库重载 bare-clear 先清账本 ⇒ 返 false ⇒ 不跑逐条清理；换魂则靠步②无条件清理）。
        /// N1 补强：旧版只比两个下标先后 —— 把 cleanup 移出 if 块仍会「下标在后」而骗过锁，
        /// 故改为切出那个 if 的配平块再断言块内含 cleanup，并断言 OnDestroy 里 cleanup 恰 1 处。
        /// </summary>
        [Fact]
        public void Lock02_ZoneDestroyExitsWithTokenAndCleanup()
        {
            string body = SourceLockKit.ExtractMethodBody(ZoneClassSource(), "void OnDestroy()");
            Assert.Contains("SkillZoneActivityRuntime.Exit(CasterInstanceId, ProbeSkillId, _zoneToken)", body, StringComparison.Ordinal);

            string guarded = SourceLockKit.ExtractBracedBlockAfter(
                body, "if (SkillZoneActivityRuntime.Exit(CasterInstanceId, ProbeSkillId, _zoneToken))", "OnDestroy 的 Exit 守卫");
            Assert.Contains("SkillSystem.CleanupSkillOwnedState(", guarded, StringComparison.Ordinal);
            Assert.Equal(1, Count(body, "SkillSystem.CleanupSkillOwnedState("));   // 块外不得再有第二处（含 else 分支）
        }

        // ============================================================================================
        // L3 / L4：9 条独占钩子行
        // ============================================================================================

        /// <summary>L3：四个钩子 runtime 落地后各喂一次（FootPlatform/AirJump/CraftWorkshop/WorldHook）。</summary>
        [Fact]
        public void Lock03_HookRuntimesFeedExactlyOnce()
        {
            int foot = Count(Read("src/FootPlatformRuntime.cs"), "SkillSystem.FeedHookZoneActivity(ctx)");
            int air = Count(Read("src/AirJumpRuntime.cs"), "SkillSystem.FeedHookZoneActivity(ctx)");
            int craft = Count(Read("src/CraftWorkshopRuntime.cs"), "SkillSystem.FeedHookZoneActivity(ctx)");
            int world = Count(Read("src/WorldHookRuntime.cs"), "SkillSystem.FeedHookZoneActivity(ctx)");
            Assert.Equal(1, foot);
            Assert.Equal(1, air);
            Assert.Equal(1, craft);
            Assert.Equal(1, world);

            // WorldHook 的喂入必须在 `handled` 之后（只有钩子独占且成功落地才算「开着」）
            string worldSrc = Read("src/WorldHookRuntime.cs");
            string handle = SourceLockKit.ExtractMethodBody(worldSrc, "public static bool Handle(SkillExecutionContext ctx)");
            Assert.Contains("if (handled) SkillSystem.FeedHookZoneActivity(ctx);", handle, StringComparison.Ordinal);
        }

        /// <summary>L4：喂入口内部按标记键判别（不可无条件喂——valheim_world_hook 另有 7 条非 toggle 行共用）。</summary>
        [Fact]
        public void Lock04_FeedIsGatedByMarkerKey()
        {
            string src = Read(SystemFile);
            string body = SourceLockKit.ExtractMethodBody(src, "internal static bool FeedHookZoneActivity(");
            Assert.Contains("if (d == null || !d.ToggleOrigin) return false;", body, StringComparison.Ordinal);
            Assert.Contains("SkillZoneActivitySource.Hook", body, StringComparison.Ordinal);
            // order 必须来自施放链（B-3：缺省 0 会让 StateBit 多域塌成一条）
            Assert.Contains("ctx.Skill != null ? ctx.Skill.Order : ctx.EffectiveSlot", body, StringComparison.Ordinal);
            Assert.Contains("d.Duration", body, StringComparison.Ordinal);
        }

        // ============================================================================================
        // L5 / L6 / L7：小 ticker
        // ============================================================================================

        /// <summary>L5：泵点位置 = TickToggles 之后、FootPlatform/AirJump 自毁门之前。</summary>
        [Fact]
        public void Lock05_TickerPumpedBetweenToggleTickAndSelfDestructGates()
        {
            string src = Read(PluginFile);
            int toggle = src.IndexOf("SkillSystem.TickToggles(player, soul);", StringComparison.Ordinal);
            int hook = src.IndexOf("SkillSystem.TickHookZoneActivity(player, soul);", StringComparison.Ordinal);
            int foot = src.IndexOf("FootPlatformRuntime.Tick(player, soul);", StringComparison.Ordinal);
            Assert.True(toggle >= 0 && hook > toggle, "小 ticker 必须晚于 TickToggles");
            Assert.True(foot > hook, "小 ticker 必须早于 FootPlatformRuntime.Tick（先退条目再自毁）");
        }

        /// <summary>L6：只扣 Source=Hook 的条目（域条目的 drain 归 DdPersistentZone，禁双扣/双到期）。</summary>
        [Fact]
        public void Lock06_TickerChargesHookSourceOnly()
        {
            string src = Read(SystemFile);
            string body = SourceLockKit.ExtractMethodBody(src, "public static void TickHookZoneActivity(");
            Assert.Contains("snap.Source != SkillZoneActivitySource.Hook) continue;", body, StringComparison.Ordinal);
            Assert.Contains("SkillZoneActivityRuntime.TryCollectHookDrain(", body, StringComparison.Ordinal);
            Assert.Contains("SkillZoneActivityRuntime.IsExpired(snap, now)", body, StringComparison.Ordinal);
            // N1：早退闸是「任何域活性条目」（纯 Zone 玩家也要进循环走魂变安全网）
            Assert.Contains("CountForOwner(ownerId) == 0", body, StringComparison.Ordinal);
        }

        /// <summary>L7：SoulId 安全网（缺口①乙案）+ owner 死亡门（C 级七审⑤）。</summary>
        [Fact]
        public void Lock07_TickerHasSoulIdGuardAndDeathGate()
        {
            string src = Read(SystemFile);
            string body = SourceLockKit.ExtractMethodBody(src, "public static void TickHookZoneActivity(");
            Assert.Contains("player.IsDead()", body, StringComparison.Ordinal);
            Assert.Contains("string.Equals(snap.SoulId, soul.SoulId", body, StringComparison.Ordinal);
            Assert.Contains("SkillToggleExitReason.SoulChanged", body, StringComparison.Ordinal);
            Assert.Contains("SkillToggleExitReason.Death", body, StringComparison.Ordinal);
            Assert.Contains("SkillToggleExitReason.Expired", body, StringComparison.Ordinal);
            Assert.Contains("SkillToggleExitReason.Exhausted", body, StringComparison.Ordinal);
        }

        // ============================================================================================
        // L8：数据事实（9 钩子行 / 44 标记行）
        // ============================================================================================

        /// <summary>L8：钩子行 16 条里恰 9 条带 `toggle_origin`（其余 7 条非 toggle 行必须没带）。</summary>
        [Fact]
        public void Lock08_Data_HookRowsMarkedExactlyNine()
        {
            var marked = new List<string>();
            var unmarked = new List<string>();
            int zoneRows = 0;
            int zoneMarked = 0;

            using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(DataPath())))
            {
                JsonElement root = doc.RootElement;
                JsonElement rows = root.ValueKind == JsonValueKind.Array ? root : root.GetProperty("skills");
                foreach (JsonElement row in rows.EnumerateArray())
                {
                    string skillId = row.TryGetProperty("skill_id", out JsonElement idEl) ? idEl.GetString() : "";
                    bool zoneMarkedThis = false;
                    if (row.TryGetProperty("delivery", out JsonElement delivery))
                    {
                        if (delivery.TryGetProperty("kind", out JsonElement kindEl)
                            && string.Equals(kindEl.GetString(), "persistent_zone", StringComparison.Ordinal))
                        {
                            zoneRows++;
                        }
                        if (delivery.TryGetProperty("zone", out JsonElement zone)
                            && zone.TryGetProperty("toggle_origin", out JsonElement mark)
                            && string.Equals(mark.GetString(), "1", StringComparison.Ordinal))
                        {
                            zoneMarkedThis = true;
                            zoneMarked++;
                        }
                    }

                    string handler = row.TryGetProperty("special_handler", out JsonElement shEl) ? shEl.GetString() : null;
                    if (handler != "foot_platform" && handler != "air_jump"
                        && handler != "craft_workshop" && handler != "valheim_world_hook") continue;

                    if (zoneMarkedThis) marked.Add(skillId);
                    else unmarked.Add(skillId);
                }
            }

            marked.Sort(StringComparer.Ordinal);
            unmarked.Sort(StringComparer.Ordinal);
            Assert.Equal(
                new[] { "W13_A01a", "W13_A04a", "W13_A09a", "W16_A01a", "W16_A03a", "W16_A04a", "W16_A05a", "W16_A06a", "W16_A07a" },
                marked.ToArray());
            Assert.Equal(
                new[] { "W15_A06a", "W15_A07a", "W16_A10a", "W17_A02a", "W17_A03a", "W17_A04a", "W17_A07a" },
                unmarked.ToArray());

            Assert.Equal(58, zoneRows);
            Assert.Equal(45, zoneMarked);   // 35 Spawn + 9 钩子 + 1 荆棘领域（W12_A09a 改开关型，B-1 计数）
        }

        /// <summary>只取 DdPersistentZone 类体（同文件里其它类的 Init/OnDestroy 不得干扰锚点）。</summary>
        private static string ZoneClassSource()
        {
            string src = Read(ComponentsFile);
            int at = src.IndexOf("public sealed class DdPersistentZone", StringComparison.Ordinal);
            Assert.True(at >= 0, "SkillPrimitiveComponents.cs 里找不到 DdPersistentZone");
            return src.Substring(at);
        }

        private static int Count(string text, string needle)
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

        private static string Read(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "源码文件缺失：" + path);
            return File.ReadAllText(path);
        }

        private static string DataPath()
        {
            return Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
