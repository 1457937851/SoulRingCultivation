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
    /// B 波 · T（投掷回手 + 飞雷神落点）xUnit 契约。
    ///
    /// 规格 = `E:/tools/dd-backlog/skill-rewrite/b-wave-spec.md` §5（T1–T9 / §5.3 / §5.6 / §5.8）
    /// + 拍板 #7（`destination_mode=to_throw_mark` 且必须排掉 teleport 词表）
    /// + #8（飞行到位后 0.35s 回包 + 8s 自建超时兜底）+ #9（飞盾回旋不做）+ #12（技能门控）。
    ///
    /// <para><b>为什么这组用例值得单开</b>：回手是「三段时钟 + 一道门控 + 一次字段摘空」的组合，
    /// 任何一处错都不是崩溃而是**静默丢装备**或**复制武器**——两者在端内都要玩几十次投矛才可能发现。
    /// 判据因此全部下沉到 Core 纯函数（<see cref="ThrowReturnRules"/>），宿主只做取数；
    /// 装配面（Harmony 挂点、字段摘空、账本清场）用源码锁守住。</para>
    /// </summary>
    public sealed class ThrowMarkRulesTests
    {
        // ============================================================================================
        // 一、值域：+1 值（拍板 #7）
        // ============================================================================================

        [Theory]
        [InlineData("to_throw_mark")]
        [InlineData("TO_THROW_MARK")]
        [InlineData("to throw mark")]
        [InlineData("  ToThrowMark  ")]
        public void TryParseDestinationMode_AcceptsThrowMark(string raw)
        {
            SkillDestinationMode mode;
            Assert.True(SkillDisplacementRules.TryParseDestinationMode(raw, out mode));
            Assert.Equal(SkillDestinationMode.ToThrowMark, mode);
        }

        [Fact]
        public void SurvivingDestinationModes_StayBitForBit()
        {
            // 回归：新增值不得动既有值的解析结果（枚举数值与线名都锁死，改一个就是存档/定义兼容事故）。
            // 尘 2026-12-09 推翻 C18：`to_caster` 保留（值 3），新值 plain 追加为第七个。
            Assert.Equal(SkillDestinationMode.None, Parse("none"));
            Assert.Equal(SkillDestinationMode.ToAimPoint, Parse("to_aim_point"));
            Assert.Equal(SkillDestinationMode.ToOrigin, Parse("to_origin"));
            Assert.Equal(SkillDestinationMode.ToCaster, Parse("to_caster"));
            Assert.Equal(SkillDestinationMode.ToMarkedPoint, Parse("to_marked_point"));
            Assert.Equal(SkillDestinationMode.ToMarkedPointPlain, Parse("to_marked_point_plain"));
        }

        [Fact]
        public void ThrowMark_WireRoundTrip()
        {
            Assert.Equal("to_throw_mark", SkillDisplacementRules.ToWire(SkillDestinationMode.ToThrowMark));
            Assert.Equal(SkillDestinationMode.ToThrowMark, Parse(SkillDisplacementRules.ToWire(SkillDestinationMode.ToThrowMark)));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("to_throw_markx")]   // 拼错一位
        [InlineData("throw_mark")]       // 少了 to_
        [InlineData("to_throw")]         // 少了 _mark
        public void TryParseDestinationMode_RejectsUnknown(string raw)
        {
            SkillDestinationMode mode;
            Assert.False(SkillDisplacementRules.TryParseDestinationMode(raw, out mode));
        }

        [Fact]
        public void ThrowMark_IsNotPartOfTeleportTargetsVocabulary()
        {
            // 审察 M5（拍板 #7 的并列条件）：teleport_targets 的词表是「自身位移目的地表 − none」派生出来的，
            // 新值若不被显式排除，就会变成「能写但没人实现」的死值（编辑器给得出、运行时无处消费）。
            Assert.Equal(4, SkillDisplacementRules.TeleportDestinationWireNames.Count);
            Assert.DoesNotContain("to_throw_mark", SkillDisplacementRules.TeleportDestinationWireNames);
            Assert.DoesNotContain("none", SkillDisplacementRules.TeleportDestinationWireNames);
            // 反向锁：排除不得把它从「自身位移」词表里也排掉（ToWire 仍必须产出它）
            Assert.Contains("to_throw_mark", SkillDisplacementRules.DestinationModeWireNames);
            Assert.Equal("to_throw_mark", SkillDisplacementRules.ToWire(SkillDestinationMode.ToThrowMark));
            // 语法层共用判据同样拒收它（四态门里没有它）
            SkillDestinationMode mode;
            string error;
            Assert.False(SkillDisplacementRules.TryResolveTeleportDestinationMode("to_throw_mark", out mode, out error));
            Assert.Contains("四态", error);
            // 四位合法值仍逐个放行（不能「排太狠把自己人也排了」）
            int accepted = 0;
            for (int i = 0; i < SkillDisplacementRules.TeleportDestinationWireNames.Count; i++)
            {
                Assert.True(SkillDisplacementRules.TryResolveTeleportDestinationMode(
                    SkillDisplacementRules.TeleportDestinationWireNames[i], out mode, out error));
                Assert.True(SkillDisplacementRules.IsTeleportDestinationState(mode));
                accepted++;
            }
            Assert.Equal(4, accepted);
        }

        [Fact]
        public void ThrowMark_ResolvesAsTeleportSpec()
        {
            // delivery_params 写着它就进入传送分支（IsDefault=false / Teleports=true），
            // 否则飞雷神的本发会被当普通位移跑掉。
            SkillDisplacementSpec spec;
            string error;
            Assert.True(SkillDisplacementRules.TryResolve(
                "destination_mode=to_throw_mark;distance=25", out spec, out error));
            Assert.Null(error);
            Assert.True(spec.HasDestinationMode);
            Assert.Equal(SkillDestinationMode.ToThrowMark, spec.DestinationMode);
            Assert.True(spec.Teleports);
            Assert.False(spec.IsDefault);
        }

        // ============================================================================================
        // 二、门控（拍板 #12 选项 b：只 W04_A04a 开着才回手）
        // ============================================================================================

        [Fact]
        public void ShouldArm_RequiresAllFourConditions()
        {
            Assert.True(ThrowReturnRules.ShouldArm(true, true, true, true));

            // 逐条反转：任何一条不成立都不接管（少判一条 = 改了不该改的玩家的原版投矛体验）
            Assert.False(ThrowReturnRules.ShouldArm(false, true, true, true));   // 总开关关
            Assert.False(ThrowReturnRules.ShouldArm(true, false, true, true));   // 别人投的（T6）
            Assert.False(ThrowReturnRules.ShouldArm(true, true, false, true));   // 门控技没开
            Assert.False(ThrowReturnRules.ShouldArm(true, true, true, false));   // 原版本来就不掉物（T8）
        }

        [Fact]
        public void ShouldTrackMark_IgnoresGate_SoTeleportWorksWithToggleOff()
        {
            // 落点记录不属于「回手」（#12 只约束回手）：关掉回身枪照样要能记落点，
            // 否则飞雷神单独带上就永远只能回落瞄准点（T7 的 Given 就永远不成立）。
            Assert.True(ThrowReturnRules.ShouldTrackMark(true, true, true));
            Assert.False(ThrowReturnRules.ShouldArm(true, true, false, true));   // 但回手不做
        }

        [Fact]
        public void GatingSkillId_IsTheReturnSpearToggle()
        {
            Assert.Equal("W04_A04a", ThrowReturnRules.GatingSkillId);
        }

        // ============================================================================================
        // 三、三段时钟（拍板 #8）
        // ============================================================================================

        [Fact]
        public void TimingConstants_AreTheRuledValues()
        {
            // 三个数就是玩家能感觉到的三件事：落地后多久回、空放多久兜底、落点存多久。
            Assert.Equal(0.35f, ThrowReturnRules.ReturnDelaySeconds);
            Assert.Equal(8f, ThrowReturnRules.MaxFlightSeconds);
            Assert.Equal(30f, ThrowReturnRules.MarkValidSeconds);
        }

        [Fact]
        public void Decide_NoTriggerWhileFlyingOrWaiting()
        {
            Assert.Equal(ThrowReturnTrigger.None,
                ThrowReturnRules.Decide(true, false, 0f, 100f, 101f));            // 还在飞
            Assert.Equal(ThrowReturnTrigger.None,
                ThrowReturnRules.Decide(true, true, 10.34f, 100f, 10.34f - 0.01f)); // 命中延迟未到
        }

        [Fact]
        public void Decide_HitDelayElapsed_AtExactDeadline()
        {
            // 命中时刻 = 10.00 ⇒ ReturnAt = 10.35；10.34 不回，10.35 回（边界含等号）
            Assert.Equal(ThrowReturnTrigger.None,
                ThrowReturnRules.Decide(true, true, 10.35f, 10f, 10.34f));
            Assert.Equal(ThrowReturnTrigger.HitDelayElapsed,
                ThrowReturnRules.Decide(true, true, 10.35f, 10f, 10.35f));
            Assert.Equal(ThrowReturnTrigger.HitDelayElapsed,
                ThrowReturnRules.Decide(true, true, 10.35f, 10f, 10.36f));
        }

        [Fact]
        public void Decide_TimeoutFallback_AtEightSeconds()
        {
            // 空放 / 落海：没有任何命中，靠自建 8s 时钟兜底（原版 m_ttl 命中后会压成 1s，不能用）
            Assert.Equal(ThrowReturnTrigger.None,
                ThrowReturnRules.Decide(true, false, 0f, 100f, 107.99f));
            Assert.Equal(ThrowReturnTrigger.TimeoutFallback,
                ThrowReturnRules.Decide(true, false, 0f, 100f, 108f));
            Assert.Equal(ThrowReturnTrigger.TimeoutFallback,
                ThrowReturnRules.Decide(true, false, 0f, 100f, 130f));   // 超时已久也必须回（绝不丢）
        }

        [Fact]
        public void Decide_ProjectileGone_WinsOverEverything()
        {
            // 弹体被原版销毁（TTL / 场景卸载 / 被打掉）⇒ 立刻兜底。
            // 这条必须排在命中延迟之前：命中后原版只剩 1s（m_ttl = m_stayTTL），
            // 只要有一帧弹体先没了，晚判一步就是永久丢一把矛。
            Assert.Equal(ThrowReturnTrigger.ProjectileGone,
                ThrowReturnRules.Decide(false, false, 0f, 100f, 100.1f));
            Assert.Equal(ThrowReturnTrigger.ProjectileGone,
                ThrowReturnRules.Decide(false, true, 100.35f, 100f, 100.5f));
            Assert.Equal(ThrowReturnTrigger.ProjectileGone,
                ThrowReturnRules.Decide(false, true, 100.35f, 100f, 999f));
        }

        [Fact]
        public void Decide_NegativeElapsed_DoesNotTriggerTimeout()
        {
            // 时钟回退（联机重连后 Time.time 归零）不得误解成「飞了很久」
            Assert.Equal(ThrowReturnTrigger.None,
                ThrowReturnRules.Decide(true, false, 0f, 100f, 3f));
        }

        // ============================================================================================
        // 四、落点有效性（T4 / T7）
        // ============================================================================================

        [Fact]
        public void MarkFreshness_ThirtySecondsWindow()
        {
            Assert.False(ThrowReturnRules.IsMarkFresh(false, 0f, 0f));       // 没有落点
            Assert.True(ThrowReturnRules.IsMarkFresh(true, 100f, 100f));     // 刚落地
            Assert.True(ThrowReturnRules.IsMarkFresh(true, 100f, 129.99f));
            Assert.True(ThrowReturnRules.IsMarkFresh(true, 100f, 130f));     // 边界含等号
            Assert.False(ThrowReturnRules.IsMarkFresh(true, 100f, 130.01f)); // 过期
        }

        [Fact]
        public void MarkFreshness_RejectsBackwardsClock()
        {
            Assert.False(ThrowReturnRules.IsMarkFresh(true, 100f, 99.9f));
        }

        [Fact]
        public void NoMarkNotice_IsSingleSourced()
        {
            Assert.Equal("无投掷标记，已按瞄准点结算", ThrowReturnRules.NoMarkNotice);
            Assert.Equal("飞雷神：无投掷标记，已按瞄准点结算", ThrowReturnRules.ComposeNoMarkNotice("飞雷神"));
            Assert.Equal(ThrowReturnRules.NoMarkNotice, ThrowReturnRules.ComposeNoMarkNotice(""));
            Assert.Equal(ThrowReturnRules.NoMarkNotice, ThrowReturnRules.ComposeNoMarkNotice(null));
        }

        // ============================================================================================
        // 五、数据补丁（两条定义落到真实内置库）
        // ============================================================================================

        [Fact]
        public void ShippedLibrary_ReturnSpearIsGatedToggle_AndKeepsAnActualPayload()
        {
            SkillDefV3 def = Shipped("W04_A04a");
            // 片 4a-2 搬库：v4 无 toggle 层（B15：zone 层 + toggle_origin 标记承载，域活性账本 4c-3 接回）。
            // 本锁的意图不变：这行必须是「开关型持续域」，不是一次性瞬发。
            Assert.Null(def.Toggle);
            Assert.Equal(SkillDelivery.PersistentZone, def.Delivery);
            string origin;
            Assert.True(def.DeliveryParams.TryGetValue(SkillParamRules.ToggleOriginParamKey, out origin) && origin == "1",
                "W04_A04a 缺 toggle_origin=1（开关型身份丢了）");
            // 回手的使能标记**就是 toggle 态本身**（ThrowReturnRules.GatingSkillId），不靠载荷表达；
            // 但载荷**不能清空**：编译门只放行 empower / dash_move 的空载荷（instant 技空载荷 = 硬错误），
            // 且凭空加一个无人读的惰性旗标就是「键在没人读」。故保留开启期的 +20% 攻速作为开关的实际效果。
            Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.ApplyBuff, def.Payloads[0].Kind);
            Assert.Equal("attack_speed_pct", def.Payloads[0].Params["stat"]);
            // [规格同步 · 2026-12-25 组合拳批] Step2 attack_speed_pct 20→40
            Assert.Equal("40", def.Payloads[0].Params["value"]);
            Assert.False(def.DescAuto);
            Assert.Contains("飞回背包", def.DisplayDesc);
            Assert.DoesNotContain("缺口占位", def.DisplayDesc);
        }

        [Fact]
        public void ShippedLibrary_FlyingThunderGodUsesThrowMark()
        {
            SkillDefV3 def = Shipped("W04_A05a");
            Assert.Equal(SkillDelivery.DashMove, def.Delivery);
            string raw;
            Assert.True(def.DeliveryParams.TryGetValue("destination_mode", out raw));
            Assert.Equal("to_throw_mark", raw);
            // 距离仍收口 50（2026-12-22 位移距离翻倍 25→50；文案「最远 50 米」必须与参数一致）
            Assert.Equal("50", def.DeliveryParams["distance"]);
            SkillDisplacementSpec spec;
            string error;
            Assert.True(SkillDisplacementRules.TryResolve(
                SkillParamMap.FromDictionary(def.DeliveryParams, ""), out spec, out error));
            Assert.Null(error);
            Assert.Equal(SkillDestinationMode.ToThrowMark, spec.DestinationMode);
            Assert.False(def.DescAuto);
            Assert.DoesNotContain("缺口占位", def.DisplayDesc);
        }

        [Fact]
        public void ShippedLibrary_StillParsesEveryDefinitionWithTheNewValue()
        {
            // 「+1 值域」的硬条件：整库编译不得因为新值多一条红/拒绝载入。
            IReadOnlyList<SkillDefV3> defs = ShippedAll();
            Assert.Equal(1562, defs.Count);   // 【S 系落库波 2026-12-07】1010 → 1082（+72 条 S 系 Boss 主动技）（+495 条 CSV 被动）→ 1082（+72 条 S 系 Boss 主动）
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def.DeliveryParams == null || def.DeliveryParams.Count == 0) continue;
                SkillDisplacementSpec spec;
                string error;
                Assert.True(SkillDisplacementRules.TryResolve(
                        SkillParamMap.FromDictionary(def.DeliveryParams, ""), out spec, out error),
                    def.SkillId + " 的 delivery_params 解析失败：" + error);
            }
        }

        // ============================================================================================
        // 六、源码锁（装配面：Harmony 挂点 / 字段摘空 / 账本清场 / 派生过滤）
        // ============================================================================================

        private const string RuntimePath = "src/ThrowReturnRuntime.cs";
        private const string PluginPath = "src/DouluoDalu.cs";
        private const string HookPath = "src/SkillSpecialHooks.cs";
        private const string DisplacementPath = "src/Core/SkillDisplacementRules.cs";
        private const string TraversalPath = "src/TraversalRuntime.cs";

        [Fact]
        public void Lock_SpawnItemIsNulledExactlyOnce()
        {
            // 这一行是整套回手的支点：删掉 ⇒ 原件由 m_spawnItem 与账本同时持有 ⇒ 命中时掉一份副本
            //（端内症状「地上出现第二把矛」），且回包后玩家多一把。
            string src = ReadSource(RuntimePath);
            Assert.Equal(1, CountOccurrences(src, "m_spawnItem = null"));
        }

        [Fact]
        public void Lock_ReturnGoesThroughInventoryAddItemOncePerPath()
        {
            string src = ReadSource(RuntimePath);
            // 回手点（ReturnOne）：入库 1 处；退世界清场（ClearAll）另有 1 处入库兜底归还。
            // 两个路径各 1 处，禁在别处另开第三处「直接塞背包」的旁路。
            Assert.Equal(1, CountOccurrences(ExtractMethod(src, "private static void ReturnOne("), "inventory.AddItem("));
            Assert.Equal(1, CountOccurrences(ExtractMethod(src, "public static void ClearAll()"), "inventory.AddItem("));
            Assert.Equal(2, CountOccurrences(src, "inventory.AddItem("));
            // 还不了必须落在脚下（T5 不吞），同一文件里必须有就地掉落点
            Assert.True(CountOccurrences(src, "ItemDrop.DropItem(") >= 1);
        }

        [Fact]
        public void Lock_TickIsWiredExactlyOnceAndBeforeTheMasterSwitch()
        {
            string src = ReadSource(PluginPath);
            Assert.Equal(1, CountOccurrences(src, "ThrowReturnRuntime.Tick();"));
            // 必须在 `if (!CfgEnabled.Value) return;` **这一句**之前（否则总开关中途关掉 ⇒ 空中的矛永远回不来）。
            // 注意注释里也写了同一串字（本仓惯例），所以不能拿全文首个命中当锚点：
            // 取 Tick 之后出现的第一个就是真语句。
            int tick = src.IndexOf("ThrowReturnRuntime.Tick();", StringComparison.Ordinal);
            Assert.True(tick > 0);
            int update = src.IndexOf("void Update()", StringComparison.Ordinal);
            Assert.True(update > 0 && update < tick, "ThrowReturnRuntime.Tick() 必须写在 Update 里");
            int gate = src.IndexOf("if (!CfgEnabled.Value) return;", tick, StringComparison.Ordinal);
            Assert.True(gate > tick, "ThrowReturnRuntime.Tick() 必须挂在总开关早退之前");
        }

        [Fact]
        public void Lock_HarmonyPatchesAreSetupAndOnHitOnly()
        {
            string src = ReadSource(RuntimePath);
            Assert.Equal(1, CountOccurrences(src, "[HarmonyPatch(typeof(Projectile), \"Setup\")]"));
            Assert.Equal(1, CountOccurrences(src, "[HarmonyPatch(typeof(Projectile), \"OnHit\")]"));
            // 参数用目标方法的命名参数（m_owner 是 private，禁反射读）
            Assert.Contains("Character owner", src);
            Assert.Contains("ItemDrop.ItemData item", src);
            Assert.Contains("Vector3 hitPoint", src);
        }

        [Fact]
        public void Lock_ToggleGateIsCheckedExactlyOnceInSetupPath()
        {
            // 拍板 #12 选项 b 的唯一判据：Setup 路径上恰好一次 IsActive（多一次 = 两处各自决定，会漂）
            string src = ReadSource(RuntimePath);
            Assert.Equal(1, CountOccurrences(src, "SkillToggleRuntime.IsActive("));
            Assert.Contains("ThrowReturnRules.GatingSkillId", src);
        }

        [Fact]
        public void Lock_ClearAllIsHookedOnWorldExitOnce()
        {
            string src = ReadSource(HookPath);
            Assert.Equal(1, CountOccurrences(src, "ThrowReturnRuntime.ClearAll();"));
        }

        [Fact]
        public void Lock_TeleportNamesBuilderExcludesAtLeastTwo()
        {
            // 审察 M5：派生过滤必须显式排掉 none 与新值（≥2 条 continue）
            string src = ReadSource(DisplacementPath);
            int start = src.IndexOf("private static IReadOnlyList<string> BuildTeleportDestinationNames()", StringComparison.Ordinal);
            Assert.True(start > 0, "找不到 BuildTeleportDestinationNames");
            int end = src.IndexOf("/// <summary>`teleport_targets` 目的地四态文案", start, StringComparison.Ordinal);
            Assert.True(end > start);
            string body = src.Substring(start, end - start);
            Assert.True(CountOccurrences(body, "continue;") >= 2, "派生过滤的排除项少于 2 条");
            Assert.Contains("ToWire(SkillDestinationMode.ToThrowMark)", body);
        }

        [Fact]
        public void Lock_TraversalConsumesTheMark()
        {
            string src = ReadSource(TraversalPath);
            Assert.Equal(1, CountOccurrences(src, "case SkillDestinationMode.ToThrowMark:"));
            Assert.Equal(1, CountOccurrences(src, "ThrowReturnRuntime.TryConsumeMark("));
            // 无落点回落瞄准点 + 提示（T7），不是整发拒绝
            Assert.Contains("ThrowReturnRules.ComposeNoMarkNotice(", src);
        }

        // ============================================================================================
        // 本地 helper（与 HookDurationRulesTests 同口径）
        // ============================================================================================

        private static SkillDestinationMode Parse(string raw)
        {
            SkillDestinationMode mode;
            Assert.True(SkillDisplacementRules.TryParseDestinationMode(raw, out mode), "应能解析：" + raw);
            return mode;
        }

        private static IReadOnlyList<SkillDefV3> ShippedAll()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static SkillDefV3 Shipped(string skillId)
        {
            IReadOnlyList<SkillDefV3> defs = ShippedAll();
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            throw new InvalidOperationException("内置库里没有 " + skillId);
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static int CountOccurrences(string text, string needle)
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

        /// <summary>截出某个方法体（从签名起，到下一个「分隔注释块」为止；测试专用的粗略切片）。</summary>
        private static string ExtractMethod(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到方法签名：" + signature);
            int end = src.IndexOf("// ====", start, StringComparison.Ordinal);
            if (end < 0) end = src.Length;
            return src.Substring(start, end - start);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
