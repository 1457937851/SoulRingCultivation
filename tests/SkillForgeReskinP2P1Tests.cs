using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 2026-12-07 换皮片 2′ **主模型档事后补审**的 P1 项补测（裁决「可接受、无 P0」+ 5 项 P1 应改）。
    ///
    /// 本文件只补「原片漏掉的测试」，不改产品口径：
    ///   ① 全库 sweep：真 v3 库逐条「复制为自定义」⇒ 生成 id 两两唯一 + 两道 id 形态红全绿；
    ///   ② 被动模板复制：id 形态合法 + <c>Enabled=false</c> 后**不进被动池**（PassiveEntries/PassiveRows）+ 机制字段不变；
    ///   ③ 共享哨兵副本：清 <c>shared_for</c> 后**确实**出 <c>shared_for_required</c> 红（P1-3「红码不能被成功文案盖掉」的行为依据）；
    ///   ④ 机制保真：富机制 def（empower + toggle 均有值）经 JSON 往返 + 身份改写后逐字段未丢（更强的全文断言在末尾）；
    ///   ⑤ P1-1 房主/单人直存署名（源码锁，宿主类进不了离线测试进程）；
    ///   ⑥ P1-3 / P1-4 文案与拼接（Core 纯函数 + 面板接线锁）；
    ///   ⑦ P1-5 冒牌件音效后门（形态判据行为面 + 宿主注册循环源码锁）。
    /// </summary>
    // P7：本类调 SkillForgeCopyAsCustom.ApplyCustomIdentity ⇒ 会读静态注入点 ShortCodeProvider；
    // 与临时改写该注入点的测试同放 StaticRuntimeState 串行（同 MaxRingsParameterizationTests 先例）。
    [Collection("StaticRuntimeState")]
    public sealed class SkillForgeReskinP2P1Tests
    {
        // ============================================================================================
        // 一、全库 sweep（真 v3 库逐条复制）
        // ============================================================================================

        [Fact]
        public void Sweep_ShippedLibraryCopies_ProduceUniqueIds_ThatPassBothIdShapeReds()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            Assert.True(defs.Count >= 1000, "内置库条数异常（" + defs.Count + " 条），全库 sweep 失去意义");

            SkillDefLintOptions options = SkillUserLibraryAdmission.UserLibraryLintOptions();
            var produced = new Dictionary<string, string>(StringComparer.Ordinal);

            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                // 防撞面刻意传 null：生产路径会递增长集合，那样「唯一」是构造出来的；
                // 传 null 才能证明**每条定义自己的内容**就足以产出互不相同的 id（本库实测 1082/1082 全不同）。
                string id = SkillForgeCopyAsCustom.ApplyCustomIdentity(def, null);

                Assert.False(string.IsNullOrEmpty(id), "复制产出了空 id（来源：" + def.Name + "）");
                Assert.StartsWith(SkillForgeCopyAsCustom.SkillIdPrefix, id);
                Assert.True(id.Length <= SkillForgeCopyAsCustom.MaxSkillIdLength,
                    "复制 id 超长（" + id.Length + " > " + SkillForgeCopyAsCustom.MaxSkillIdLength + "）：" + id);

                // ① 两两唯一（同 id 只会被后到者挤成 _2，这里传 null 所以撞了就是真撞）
                string firstOwner;
                Assert.False(produced.TryGetValue(id, out firstOwner),
                    "两条不同来源复制出了同一个 id：" + id + "（来源 A=" + firstOwner + "，来源 B=" + def.Name + "）");
                produced.Add(id, def.Name);

                // ② 两道 id 形态红必须全绿（用户库口径 = 治理档阈值 + 基线形态红 + 剥后缀变体形态红）
                Assert.False(SkillUserLibraryAdmission.IsBaselineIdShape(id), "生成 id 是基线形态：" + id);
                SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, options);
                Assert.False(HasCode(report, SkillDefV3Lint.RSkillIdBaselineShape), "生成 id 撞了基线形态红：" + id);
                Assert.False(HasCode(report, SkillDefV3Lint.RSkillIdBaselineVariantShape), "生成 id 撞了基线变体形态红：" + id);
            }

            Assert.Equal(defs.Count, produced.Count);
        }

        // ============================================================================================
        // 二、被动模板复制
        // ============================================================================================

        [Fact]
        public void PassiveTemplateCopy_IdShapeOk_StaysOutOfPassivePoolUntilEnabled_AndKeepsMechanism()
        {
            SkillDefV3 source = RoundTrip(FindDef("W01_P01a"));
            Assert.Equal(SkillDefKind.Passive, source.Kind);
            Assert.False(source.PassiveEffects.Count == 0, "本条被动应带效果（否则它不会进被动池，本用例的判据就空了）");
            Assert.True(source.Enabled, "库内被动应当默认启用，否则「禁用后不进池」的反证无从下手");

            SkillDefV3 copy = RoundTrip(source);
            string id = SkillForgeCopyAsCustom.ApplyCustomIdentity(copy, null);

            // ① id 形态合法（两条判据：Core 谓词 + lint 两道红）
            Assert.StartsWith(SkillForgeCopyAsCustom.SkillIdPrefix, id);
            Assert.False(SkillUserLibraryAdmission.IsBaselineIdShape(id), "被动副本 id 落进基线形态：" + id);
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(copy, SkillUserLibraryAdmission.UserLibraryLintOptions());
            Assert.False(HasCode(report, SkillDefV3Lint.RSkillIdBaselineShape), "被动副本 id 撞基线形态红：" + id);
            Assert.False(HasCode(report, SkillDefV3Lint.RSkillIdBaselineVariantShape), "被动副本 id 撞基线变体形态红：" + id);

            // ② Enabled=false ⇒ 不进池（被动有自己的一条进池通道，必须四张表全空——只看 Entries 会漏掉被动面）
            Assert.False(copy.Enabled);
            SkillCustomRegistryResult off = SkillCustomGrantRegistry.Build(new[] { copy });
            Assert.Empty(off.Entries);
            Assert.Empty(off.Plans);
            Assert.Empty(off.PassiveEntries);
            Assert.Empty(off.PassiveRows);

            // 反证（让上一条有牙）：同一条定义打开启用就必须真进被动池
            copy.Enabled = true;
            SkillCustomRegistryResult on = SkillCustomGrantRegistry.Build(new[] { copy });
            Assert.True(on.PassiveEntries.Count == 1, "启用后应恰进被动抽签池 1 条，实际 " + on.PassiveEntries.Count + " 条");
            Assert.True(on.PassiveRows.Count == 1, "启用后应恰合成 1 行被动行，实际 " + on.PassiveRows.Count + " 行");
            Assert.Equal(id, on.PassiveEntries[0].SkillId);
            copy.Enabled = false;

            // ③ 机制字段不变（被动效果表逐键 + 触发/机率/内置冷却三件）
            Assert.Equal(source.PassiveEffects.Count, copy.PassiveEffects.Count);
            foreach (KeyValuePair<string, string> kv in source.PassiveEffects)
            {
                Assert.True(copy.PassiveEffects.ContainsKey(kv.Key), "被动效果键丢了：" + kv.Key);
                Assert.Equal(kv.Value, copy.PassiveEffects[kv.Key]);
            }
            Assert.Equal(source.PassiveMode, copy.PassiveMode);
            Assert.Equal(source.PassiveTrigger, copy.PassiveTrigger);
            Assert.Equal(source.PassiveChance, copy.PassiveChance);
            Assert.Equal(source.PassiveIcd, copy.PassiveIcd);
        }

        // ============================================================================================
        // 三、共享哨兵副本（P1-3 的行为依据）
        // ============================================================================================

        [Fact]
        public void SharedSentinelCopy_ClearingSharedFor_ReallyEmitsSharedForRequiredRed()
        {
            SkillDefV3 source = RoundTrip(FindDef("SHARED_WARCRY"));
            Assert.Equal(SkillDefV3Wire.SharedWuhunId, source.WuhunId);
            Assert.False(source.SharedFor.Count == 0, "共享哨兵必须带 shared_for，否则本用例的前提不成立");

            // 反证先行：**不清** shared_for 时同一份定义没有这条红（说明这条红确实由「清空」触发，不是常驻噪声）
            SkillDefV3 untouched = RoundTrip(source);
            SkillDefLintReport before = SkillDefV3Lint.LintSingle(untouched, SkillForgeEditing.BudgetLintOptions());
            Assert.False(HasCode(before, SkillDefV3Lint.RSharedForRequired),
                "未改动的共享定义不该有 shared_for_required 红——否则下面的断言无法归因于清空动作");

            // 复制口径：清 shared_for（副本是玩家自己的单魂技，不继承共享语义）
            SkillDefV3 copy = RoundTrip(source);
            SkillForgeCopyAsCustom.ApplyCustomIdentity(copy, null);
            Assert.Empty(copy.SharedFor);
            Assert.Equal(SkillDefV3Wire.SharedWuhunId, copy.WuhunId);   // wuhun_id 不动 ⇒ 红必然发生

            // 面板 RebuildLint 用的就是 BudgetLintOptions（SkillForgeEditing.BudgetLintOptions）⇒ 玩家真会看到这条红
            SkillDefLintReport after = SkillDefV3Lint.LintSingle(copy, SkillForgeEditing.BudgetLintOptions());
            Assert.True(HasCode(after, SkillDefV3Lint.RSharedForRequired),
                "清空 shared_for 后必须出 shared_for_required 红（P1-3 的行为依据：成功文案不得盖掉它）");
            // 且必须是**红**（RebuildLint 的「红优先」排序只保红；黄/绿会被后来的提示挤掉也无所谓）
            bool redFound = false;
            for (int i = 0; i < after.Issues.Count; i++)
            {
                if (string.Equals(after.Issues[i].Code, SkillDefV3Lint.RSharedForRequired, StringComparison.Ordinal))
                {
                    redFound = after.Issues[i].Severity == SkillDefLintSeverity.Red;
                    break;
                }
            }
            Assert.True(redFound, "shared_for_required 必须是红级（否则「红码优先显示」的整条论述落空）");
        }

        // ============================================================================================
        // 四、机制保真（富机制 def：empower + toggle 都有值）
        // ============================================================================================

        [Fact]
        public void RichMechanismDef_JsonRoundTripAndIdentityRewrite_KeepEveryMechanismField()
        {
            SkillDefV3 source = RoundTrip(FindDef("W02_A05a"));
            Assert.False(string.IsNullOrEmpty(source.VariantGroup), "本条应带变体组（复制会清它，正是要盯的字段之一）");
            Assert.True(source.Empower != null, "本条应带 empower 机制");
            // 片 4a-2 搬库：v4 没有 toggle 层（B15：开关期承载搬进 zone 层）⇒ 随包库一条 toggle 都没有。
            // 本条守卫「toggle 全字段往返保真」的价值不能跟着消失 ⇒ 给它挂一个合成开关再走往返。
            Assert.Null(source.Toggle);
            source.Toggle = new SkillDefToggleV3
            {
                Enabled = true,
                DrainPerSec = 3f,
                DrainResource = SkillResourceKind.Spirit,
                MaxDuration = 20f,
                MinOnSeconds = 1f,
                OffCdRatio = 0.5f
            };
            source.Toggle.OffPayloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Cleanse });
            Assert.True(source.Empower.AttackPayload != null, "本条应带 empower 载荷（它的 payloads 顶层空，载荷在 empower.attack_payload 里）");

            SkillDefV3 copy = RoundTrip(source);
            string id = SkillForgeCopyAsCustom.ApplyCustomIdentity(copy, null);

            // 身份四件确实被改写（否则下面「只有这四件变了」的结论没有意义）
            Assert.Equal(id, copy.SkillId);
            Assert.Equal("", copy.VariantGroup);
            Assert.Empty(copy.SharedFor);
            Assert.False(copy.Enabled);

            // 逐字段：empower 全字段
            Assert.Equal(source.Empower.WindowType, copy.Empower.WindowType);
            Assert.Equal(source.Empower.WindowTime, copy.Empower.WindowTime);
            Assert.Equal(source.Empower.WindowCount, copy.Empower.WindowCount);
            Assert.Equal(source.Empower.Repeat, copy.Empower.Repeat);
            Assert.Equal(source.Empower.HitRadius, copy.Empower.HitRadius);
            Assert.Equal(source.Empower.BounceCount, copy.Empower.BounceCount);
            Assert.Equal(source.Empower.BounceRadius, copy.Empower.BounceRadius);
            Assert.Equal(source.Empower.AttackPayload != null, copy.Empower.AttackPayload != null);
            if (source.Empower.AttackPayload != null)
            {
                Assert.Equal(source.Empower.AttackPayload.Kind, copy.Empower.AttackPayload.Kind);
                Assert.Equal(source.Empower.AttackPayload.Params.Count, copy.Empower.AttackPayload.Params.Count);
                foreach (KeyValuePair<string, string> kv in source.Empower.AttackPayload.Params)
                {
                    Assert.True(copy.Empower.AttackPayload.Params.ContainsKey(kv.Key),
                        "empower.attack_payload 参数键丢了：" + kv.Key);
                    Assert.Equal(kv.Value, copy.Empower.AttackPayload.Params[kv.Key]);
                }
            }

            // 逐字段：toggle 全字段
            Assert.Equal(source.Toggle.Enabled, copy.Toggle.Enabled);
            Assert.Equal(source.Toggle.DrainPerSec, copy.Toggle.DrainPerSec);
            Assert.Equal(source.Toggle.DrainResource, copy.Toggle.DrainResource);
            Assert.Equal(source.Toggle.MaxDuration, copy.Toggle.MaxDuration);
            Assert.Equal(source.Toggle.MinOnSeconds, copy.Toggle.MinOnSeconds);
            Assert.Equal(source.Toggle.OffCdRatio, copy.Toggle.OffCdRatio);
            Assert.Equal(source.Toggle.OffPayloads.Count, copy.Toggle.OffPayloads.Count);

            // 载荷整表
            Assert.Equal(source.Payloads.Count, copy.Payloads.Count);
            for (int i = 0; i < source.Payloads.Count; i++)
            {
                Assert.Equal(source.Payloads[i].Kind, copy.Payloads[i].Kind);
                Assert.Equal(source.Payloads[i].Params.Count, copy.Payloads[i].Params.Count);
            }

            // 最强的一条：把五个身份键还原成源值后，两份定义的 JSON **逐字节相同**
            // ⇒ ApplyCustomIdentity 除身份五件（skill_id / variant_group / shared_for / enabled / owner_id）以外
            // 一个字节都没动（漏改任何机制字段都会在这里现形）。
            SkillDefV3 restored = RoundTrip(copy);
            restored.SkillId = source.SkillId;
            restored.VariantGroup = source.VariantGroup;
            restored.SharedFor = new List<string>(source.SharedFor);
            restored.Enabled = source.Enabled;
            // D26（2026-12-17）：复制为自定义现在还把 owner_id 改写成复制者（null ⇒ 空串），属有意的规格变更，
            // 故把 OwnerId 也纳入「身份键还原」列表（不是放宽断言）。
            restored.OwnerId = source.OwnerId;
            Assert.Equal(SkillDefV3Json.Serialize(source), SkillDefV3Json.Serialize(restored));
        }

        // ============================================================================================
        // 五、P1-4 随机元素副本提示（库内 8 条 random_variant）
        // ============================================================================================

        [Fact]
        public void CopySuccessNotice_RandomVariantSource_AddsElementFixedHint()
        {
            string plain = SkillForgeCopyAsCustom.CopySuccessNotice("dd_custom_x1", false);
            string withVariant = SkillForgeCopyAsCustom.CopySuccessNotice("dd_custom_x1", true);

            Assert.Contains("dd_custom_x1", plain);
            Assert.Contains("未启用", plain);
            Assert.DoesNotContain("变体组", plain);

            // 追加而非替换：普通副本的整句必须原样留在带提示的那一份里
            Assert.StartsWith(plain, withVariant);   // 变体组提示必须是**追加**，不得改写既有成功文案
            Assert.Contains("变体组", withVariant);
            Assert.Contains("固定", withVariant);

            // 与库内真实数据对齐：W10 的 8 条 random_variant 复制后都要出这句提示
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            var randomVariantIds = new List<string>();
            for (int i = 0; i < defs.Count; i++)
            {
                if (!defs[i].RandomVariant) continue;
                randomVariantIds.Add(defs[i].SkillId);
                Assert.Contains("变体组", SkillForgeCopyAsCustom.CopySuccessNotice("dd_custom_x1", defs[i].RandomVariant));
            }
            Assert.True(randomVariantIds.Count > 0, "库内应存在 random_variant 条目（否则本条提示无从触发）");
            foreach (string expected in new[] { "W10_A01a", "W10_A01d", "W10_A05a", "W10_A05d" })
            {
                Assert.Contains(expected, randomVariantIds);
            }
        }

        // ============================================================================================
        // 六、P1-3 lint 原文与成功提示共存（追加在红之后一行）
        // ============================================================================================

        [Fact]
        public void AppendLintNotice_KeepsLintFirst_AndAppendsNoticeOnItsOwnLine()
        {
            const string red = "<color=#FF6B6B>[红] wuhun_id 是共享哨兵（shared）但 shared_for 为空</color>";
            const string notice = "<color=#B8E6B8>✓ 已复制为 dd_custom_x1（未启用：启用前不进抽签池）</color>";

            string merged = SkillForgeEditing.AppendLintNotice(red, notice);
            Assert.StartsWith(red, merged);   // 红码必须仍在第一行（P1-3：红码优先显示）
            Assert.Contains(red, merged);                       // 原文一字不改（不被截断/篡改）
            Assert.EndsWith(notice, merged);                    // 成功提示紧随其后
            Assert.Equal(red + "\n" + notice, merged);          // 恰好隔一个换行
            Assert.Equal(1, CountOccurrences(merged, red));

            // 边界：空输入不得产生前导/尾随换行，也不得吞掉另一边
            Assert.Equal("", SkillForgeEditing.AppendLintNotice(null, null));
            Assert.Equal("", SkillForgeEditing.AppendLintNotice("", "   "));
            Assert.Equal(notice, SkillForgeEditing.AppendLintNotice("", notice));
            Assert.Equal(notice, SkillForgeEditing.AppendLintNotice(null, notice));
            Assert.Equal(red, SkillForgeEditing.AppendLintNotice(red, ""));
            Assert.Equal(red, SkillForgeEditing.AppendLintNotice(red, "   "));
        }

        [Fact]
        public void PanelLock_CopyAction_AppendsNotice_InsteadOfOverwritingLint()
        {
            string body = SourceLockKit.ExtractMethodBody(
                ReadSource("src", "SkillForgePanel.cs"), "private static void OnCopyAsCustom()");

            // 修复后的形态：读当前 lint 原文 → 追加 Core 单源生成的提示
            Assert.Contains("SkillForgeEditing.AppendLintNotice(", body);
            Assert.Contains("SkillForgeCopyAsCustom.CopySuccessNotice(", body);
            Assert.Contains("source.RandomVariant", body);

            // 旧实现（整段覆盖 lint 文本）必须消失——它是 P1-3 的病灶
            Assert.DoesNotContain("s_lintText.text = \"<color=#B8E6B8>✓ 已复制为", body);
        }

        // ============================================================================================
        // 七、P1-1 房主/单人直存署名（源码锁：宿主类依赖 UnityEngine，离线测不了）
        // ============================================================================================

        [Fact]
        public void HostLock_LocalWriteDoor_SignsWithActualOperator_BeforeCommit()
        {
            string service = ReadSource("src", "SkillRegistryWriteService.cs");
            string body = SourceLockKit.ExtractMethodBody(service,
                "public static bool TryWriteDefinition(SkillDefV3 def, out string reasonZh, out SkillGovernanceVerdict verdict)");

            const string assign = "if (!string.IsNullOrEmpty(actorName)) def.Author = actorName;";
            Assert.Contains(assign, body);
            int assignAt = body.IndexOf(assign, StringComparison.Ordinal);
            int commitAt = body.IndexOf("TryWriteThroughGovernance(def, ref s_writeWindow, limits)", StringComparison.Ordinal);
            Assert.True(commitAt > 0, "写门必须委托核心管线");
            Assert.True(assignAt < commitAt, "署名必须在入册（核心管线）之前，否则写进去的还是模板署名");

            // 取不到玩家名时不得写空串（会把模板署名擦成一片空白）
            Assert.Contains("LocalActorName()", body);
            Assert.DoesNotContain("def.Author = \"\"", body);
            Assert.DoesNotContain("def.Author = string.Empty", body);

            // 玩家名取法与既有现成写法同源（Player.m_localPlayer.GetPlayerName()），不新造第二条来源
            Assert.Contains("Player.m_localPlayer", service);
            Assert.Contains("GetPlayerName()", service);
            string actor = SourceLockKit.ExtractMethodBody(service, "private static string LocalActorName()");
            Assert.Contains("Player.m_localPlayer", actor);
            Assert.Contains("GetPlayerName()", actor);
            Assert.Contains("return \"\";", actor);   // 取不到 ⇒ 空串（调用方保持原 Author）
        }

        // ============================================================================================
        // 八、P1-5 legacy 冒牌件音效后门
        // ============================================================================================

        [Theory]
        [InlineData("W01_A01", true)]        // 基线形态
        [InlineData("W01_A01a", true)]       // 基线变体形态（冒牌件的典型形状）
        [InlineData("W22_P01a", true)]       // 被动也同属基线变体形态
        [InlineData("w01_a03", true)]        // 小写写法同样认得
        [InlineData("W01_active_1", true)]   // 旧写法同属基线形态
        [InlineData("dd_custom_w01_a01a", false)]
        [InlineData("dd_custom_skill_1", false)]
        [InlineData("SHARED_WARCRY", false)]
        [InlineData("CUST_X1a", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void BaselineIdShape_CatchesExactlyTheTwoLintIdReds(string skillId, bool expected)
        {
            Assert.Equal(expected, SkillUserLibraryAdmission.IsBaselineIdShape(skillId));

            // 与两道 id 形态红**同源**交叉验证：判据为真 ⇔ 用户库口径 lint 至少报其中一条 id 形态红
            if (string.IsNullOrEmpty(skillId)) return;
            SkillDefV3 def = MinimalActiveDef(skillId);
            def.Enabled = true;
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, SkillUserLibraryAdmission.UserLibraryLintOptions());
            bool redShape = HasCode(report, SkillDefV3Lint.RSkillIdBaselineShape);
            bool redVariant = HasCode(report, SkillDefV3Lint.RSkillIdBaselineVariantShape);
            Assert.Equal(expected, redShape || redVariant);
        }

        [Fact]
        public void EnabledFalseImpostor_SlipsPastAdmission_SoTheSoundLoopNeedsItsOwnShapeGate()
        {
            // 事故复现：片 1′ 之前落盘的存量件 =「enabled=false + id=W01_A01a」（带后缀基线形态）
            SkillDefV3 impostor = MinimalActiveDef("W01_A01a");
            impostor.Enabled = false;

            // 准入层对它**整条放行**（服主有意停用，不刷假告警）——这是后门的成因，不是 bug
            List<SkillDefV3> kept = SkillUserLibraryAdmission.RejectLintRed(new[] { impostor });
            Assert.Single(kept);
            Assert.Equal("W01_A01a", kept[0].SkillId);

            // 但形态判据认得它 ⇒ 宿主音效循环据此跳过注册（P1-5 的那道闸）
            Assert.True(SkillUserLibraryAdmission.IsBaselineIdShape(kept[0].SkillId),
                "冒牌件必须被形态判据认出，否则音效闸形同虚设");

            // 反证：同一条打开启用就会被准入层拒收（说明「预检本身有效，只是够不到 disabled 件」）
            impostor.Enabled = true;
            var rejections = new List<SkillUserLibraryAdmission.Rejection>();
            List<SkillDefV3> rejected = SkillUserLibraryAdmission.RejectLintRed(new[] { impostor }, rejections);
            Assert.Empty(rejected);
            Assert.Single(rejections);
            Assert.Equal(SkillDefV3Lint.RSkillIdBaselineVariantShape, rejections[0].Code);
        }

        [Fact]
        public void HostLock_SoundRegistration_SkipsBaselineShapeIds()
        {
            string load = SourceLockKit.ExtractMethodBody(ReadSource("src", "SkillSystem.cs"),
                "private static SkillCustomRegistryResult LoadCustomDefinitions()");

            int build = load.IndexOf("SkillCustomGrantRegistry.Build(defs)", StringComparison.Ordinal);
            int gate = load.IndexOf("SkillUserLibraryAdmission.IsBaselineIdShape(userDef.SkillId)", StringComparison.Ordinal);
            int register = load.IndexOf("SkillSounds.RegisterSkillIdOverride(", StringComparison.Ordinal);

            Assert.True(build > 0, "缺少入池 Build 锚点");
            Assert.True(gate > 0, "音效注册循环必须对 id 形态再加一道闸（P1-5：enabled=false 冒牌件会绕过准入层）");
            Assert.True(register > gate, "形态闸必须在注册之前（continue 掉冒牌 id，不注册音效）");
            Assert.True(load.IndexOf("if (SkillUserLibraryAdmission.IsBaselineIdShape(userDef.SkillId)) continue;", StringComparison.Ordinal) > 0,
                "形态闸必须是 continue 形态（只跳过这一条，不中止整轮注册）");
        }

        // ============================================================================================
        // 助手
        // ============================================================================================

        private static SkillDefV3 MinimalActiveDef(string id)
        {
            var def = new SkillDefV3
            {
                SkillId = id,
                WuhunId = "W01",
                Name = "补审样例技 " + id,
                School = "强攻",
                Kind = SkillDefKind.Active,
                Targeting = SkillTargeting.EnemyCone,
                Delivery = SkillDelivery.Instant,
            };
            def.TargetParams["radius"] = "5";
            def.TargetParams["range"] = "12";
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            def.Payloads.Add(payload);
            return def;
        }

        private static bool HasCode(SkillDefLintReport report, string code)
        {
            if (report == null) return false;
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (string.Equals(report.Issues[i].Code, code, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>JSON 往返一份深拷贝（与面板同一条通路；不改输入）。</summary>
        private static SkillDefV3 RoundTrip(SkillDefV3 def)
        {
            string json = SkillDefV3Json.Serialize(def);
            SkillDefV3 copy;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out copy, out error), "JSON 往返失败：" + (error ?? ""));
            Assert.NotNull(copy);
            return copy;
        }

        private static SkillDefV3 FindDef(string skillId)
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("内置库里找不到 " + skillId);
            return null;
        }

        /// <summary>读随包内置库（文件名只从清单取，不写字面量——源码锁 L1 的红线）。</summary>
        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOccurrences(string text, string needle)
        {
            if (text == null || string.IsNullOrEmpty(needle)) return 0;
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

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(testFile), ".."));
        }
    }
}
