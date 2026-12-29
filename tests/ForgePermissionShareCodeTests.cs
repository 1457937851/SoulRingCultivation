using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 15a 玩家创造权限 + 分享码（a 片）：权限全矩阵 32 态（forge-audit 加 CanSubmit + 黑名单双关）/ 分享码往返（多模板×多形态）/ 损坏拒绝
    // （字节翻转/截断/校验和错）/ 版本拒绝（未来/未知拒绝、当前接受）/ 超长拒绝 / 编解码确定性 /
    // 敏感面（信封零玩家身份）+ 装配点源码锁（面板导出/导入按钮挂接、弹窗五条按钮接线、导入双闸
    // 调用序列、导入 Decode 异常保护、创造入口治理闸调用点、导入填编辑器六点通路、C27 提示槽与成功
    // 文案拼接、四元组实机符号）+ 变异自证逐条实测真红（删生产调用点/清方法体，禁止以插入注释制造红——
    // 21 波硬教训）。
    // 源码锁口径：宿主程序集引用 Unity，测试项目只编 Core，故读宿主源码文本断言（仓库既有先例
    // AimFeedbackRulesTests 同款 ReadSource/ExtractMethodBody/StripComments 助手）。
    // ============================================================================================
    public sealed class ForgePermissionShareCodeTests
    {
        // ============================================================================================
        // A. 权限判定全矩阵 32 态（16 态四参 × 黑名单双关）
        // ============================================================================================

        [Fact]
        public void PermissionMatrix_All32States_MatchForgeAuditTable()
        {
            for (int s = 0; s < 2; s++)
            {
                for (int h = 0; h < 2; h++)
                {
                    for (int a = 0; a < 2; a++)
                    {
                        for (int p = 0; p < 2; p++)
                        {
                            bool isServer = s == 1, isHost = h == 1, isAdmin = a == 1, allowPlayers = p == 1;
                            bool contradiction = isHost && !isServer; // 客机自称服主 → 整体 fail-closed

                            // 四参版（forge-audit §4.4）：CanSubmit 恒 true（非矛盾）；CanCreate=false 不再是拒绝理由（走待审路由）
                            ForgePermissionVerdict v = ForgePermission.Evaluate(isServer, isHost, isAdmin, allowPlayers);
                            Assert.Equal(!contradiction, v.CanUse);
                            Assert.Equal(!contradiction && (isHost || isAdmin || allowPlayers), v.CanCreate);
                            Assert.Equal(!contradiction, v.CanSubmit);
                            Assert.Equal(contradiction ? ForgePermission.KeyDenied : "", v.ReasonKey);

                            // 五参版（独特技黑名单）：CanCreate=false 且 CanSubmit=false，拒绝原因 = LockReasonKey
                            ForgePermissionVerdict unique = ForgePermission.Evaluate(isServer, isHost, isAdmin, allowPlayers, "W16_A03a");
                            Assert.Equal(v.CanUse, unique.CanUse);
                            Assert.False(unique.CanCreate);
                            Assert.False(unique.CanSubmit);
                            Assert.Equal(ForgeUniqueSkillCatalog.LockReasonKey, unique.ReasonKey);
                        }
                    }
                }
            }
        }

        [Fact]
        public void SinglePlayerLocalSemantics_HostCanUseAndCreate()
        {
            // 单人本地语义（写死并锁）：本机玩家=服主（isServer=true → 调用点 isHost=true）→ 可造入口可用。
            ForgePermissionVerdict v = ForgePermission.Evaluate(true, true, false, false);
            Assert.True(v.CanUse);
            Assert.True(v.CanCreate);
            Assert.True(v.CanSubmit);
            Assert.Equal("", v.ReasonKey);
        }

        [Fact]
        public void DefaultPlayer_UseOnly_SubmitToQueue()
        {
            // D3 默认档（forge-audit 后）：玩家可用、不可直入池、可投稿待审（CanSubmit=true；不再拒绝）。
            ForgePermissionVerdict v = ForgePermission.Evaluate(false, false, false, false);
            Assert.True(v.CanUse);
            Assert.False(v.CanCreate);
            Assert.True(v.CanSubmit);
            Assert.Equal("", v.ReasonKey);
        }

        [Fact]
        public void ContradictoryHostClaimOnClient_FailClosed()
        {
            // 客机自称服主=矛盾输入：即使 admin/开关全开也整体拒绝（防调用点误传/伪造）。
            ForgePermissionVerdict v = ForgePermission.Evaluate(false, true, true, true);
            Assert.False(v.CanUse);
            Assert.False(v.CanCreate);
            Assert.False(v.CanSubmit);
            Assert.Equal(ForgePermission.KeyDenied, v.ReasonKey);
        }

        [Fact]
        public void PlayerCreationSwitch_OpensCreate_ForGuestPlayer()
        {
            // 服主审查关（第 4 参 serverAllowsPlayerCreate=true = 玩家可直入池/免审）→ 客机玩家可直入池。
            ForgePermissionVerdict v = ForgePermission.Evaluate(false, false, false, true);
            Assert.True(v.CanUse);
            Assert.True(v.CanCreate);
            Assert.True(v.CanSubmit);
            Assert.Equal("", v.ReasonKey);
        }

        [Fact]
        public void AdminListMember_CanCreate_RegardlessOfSwitch()
        {
            ForgePermissionVerdict v = ForgePermission.Evaluate(false, false, true, false);
            Assert.True(v.CanUse);
            Assert.True(v.CanCreate);
            Assert.True(v.CanSubmit);
        }

        [Fact]
        public void DedicatedServerContext_NoHostNoAdminNoSwitch_SubmitToQueue()
        {
            // 专用服无本地玩家语境（面板不会调用）；若被调用：非管理员且开关关 → 不可直入池、可投稿待审。
            ForgePermissionVerdict v = ForgePermission.Evaluate(true, false, false, false);
            Assert.True(v.CanUse);
            Assert.False(v.CanCreate);
            Assert.True(v.CanSubmit);
            Assert.Equal("", v.ReasonKey);
        }

        // ============================================================================================
        // B. 分享码往返 / 确定性 / 敏感面
        // ============================================================================================

        [Fact]
        public void Roundtrip_ArchetypeTemplates_PreserveCanonicalJson()
        {
            var templates = SkillDefV3TemplateSeeds.BuildArchetypes();
            Assert.NotEmpty(templates);
            foreach (var t in templates)
            {
                Assert.NotNull(t.Definition);
                ShareCodeEncodeResult enc = SkillShareCode.Encode(t.Definition);
                Assert.True(enc.Ok, "encode failed: " + enc.ErrorKey + "/" + enc.Detail);
                ShareCodeDecodeResult dec = SkillShareCode.Decode(enc.Code);
                Assert.True(dec.Ok, "decode failed: " + dec.ErrorKey + "/" + dec.Detail);
                Assert.Equal(SkillDefV3Json.Serialize(t.Definition), SkillDefV3Json.Serialize(dec.Def));
            }
        }

        [Fact]
        public void Roundtrip_MinimalHandcraftedDef()
        {
            var def = new SkillDefV3
            {
                SkillId = "dd_test_share_min",
                Name = "测试分享",
                DefVersion = SkillDefV3Migrator.CurrentDefVersion,
            };
            ShareCodeEncodeResult enc = SkillShareCode.Encode(def);
            Assert.True(enc.Ok, enc.ErrorKey);
            ShareCodeDecodeResult dec = SkillShareCode.Decode(enc.Code);
            Assert.True(dec.Ok, dec.ErrorKey);
            Assert.Equal(SkillDefV3Json.Serialize(def), SkillDefV3Json.Serialize(dec.Def));
        }

        [Fact]
        public void Decode_AcceptsSurroundingWhitespace()
        {
            var def = new SkillDefV3 { SkillId = "dd_test_share_ws", DefVersion = SkillDefV3Migrator.CurrentDefVersion };
            string code = SkillShareCode.Encode(def).Code;
            ShareCodeDecodeResult dec = SkillShareCode.Decode("  " + code + "\r\n");
            Assert.True(dec.Ok, dec.ErrorKey);
        }

        [Fact]
        public void Determinism_SameInputSameCode()
        {
            var t = SkillDefV3TemplateSeeds.BuildArchetypes()[0];
            string code1 = SkillShareCode.Encode(t.Definition).Code;
            string code2 = SkillShareCode.Encode(t.Definition).Code;
            Assert.Equal(code1, code2);
        }

        [Fact]
        public void Code_BeginsWithMagicBase64()
        {
            var def = new SkillDefV3 { SkillId = "dd_test_share_magic", DefVersion = SkillDefV3Migrator.CurrentDefVersion };
            string code = SkillShareCode.Encode(def).Code;
            Assert.StartsWith("RFND", code, StringComparison.Ordinal); // "DSC" 的 Base64
        }

        [Fact]
        public void CodecFile_ContainsNoPlayerIdentityTokens()
        {
            // 敏感面：信封零玩家身份/世界信息——编解码纯核心禁止引用玩家/网络/世界符号。
            string src = StripComments(ReadSource("src", "Core", "SkillShareCode.cs"));
            Assert.DoesNotContain("ZNet", src);
            Assert.DoesNotContain("Player", src);
            Assert.DoesNotContain("World", src);
            Assert.DoesNotContain("m_localPlayer", src);
            Assert.DoesNotContain("GetPlayerName", src);
        }

        // ============================================================================================
        // C. 拒绝路径（损坏/超长/版本，全部拒绝 + 精确 ErrorKey）
        // ============================================================================================

        [Fact]
        public void Encode_NullDef_ReturnsExportNoneKey()
        {
            ShareCodeEncodeResult r = SkillShareCode.Encode(null);
            Assert.False(r.Ok);
            Assert.Equal(SkillShareCode.KeyExportNone, r.ErrorKey);
        }

        [Fact]
        public void Encode_NaNDefinition_ThrowsArgumentException()
        {
            // 与 SkillDefV3Json.Serialize 同契约：NaN 上抛（Core 零 catch；面板层 catch+Log 转人话）。
            var def = new SkillDefV3 { SkillId = "dd_test_share_nan", DmgScale = float.NaN };
            Assert.Throws<ArgumentException>(() => SkillShareCode.Encode(def));
        }

        [Fact]
        public void Encode_OversizeJson_RejectedTooLong()
        {
            var def = new SkillDefV3
            {
                SkillId = "dd_test_share_big",
                DisplayDesc = new string('x', SkillShareCode.MaxCanonicalJsonBytes + 1024),
            };
            ShareCodeEncodeResult r = SkillShareCode.Encode(def);
            Assert.False(r.Ok);
            Assert.Equal(SkillShareCode.KeyTooLong, r.ErrorKey);
        }

        [Fact]
        public void Decode_NullAndEmpty_RejectedEmpty()
        {
            Assert.Equal(SkillShareCode.KeyEmpty, SkillShareCode.Decode(null).ErrorKey);
            Assert.Equal(SkillShareCode.KeyEmpty, SkillShareCode.Decode("   ").ErrorKey);
        }

        [Fact]
        public void Decode_NonBase64_RejectedCorrupt()
        {
            ShareCodeDecodeResult r = SkillShareCode.Decode("!!!not-base64!!!");
            Assert.False(r.Ok);
            Assert.Equal(SkillShareCode.KeyCorrupt, r.ErrorKey);
        }

        [Fact]
        public void Decode_TooShortPacket_RejectedCorrupt()
        {
            ShareCodeDecodeResult r = SkillShareCode.Decode("AAAA");
            Assert.False(r.Ok);
            Assert.Equal(SkillShareCode.KeyCorrupt, r.ErrorKey);
        }

        [Fact]
        public void Decode_TooLongCodeString_RejectedTooLong()
        {
            string tooLong = new string('A', SkillShareCode.MaxEncodedChars + 1);
            ShareCodeDecodeResult r = SkillShareCode.Decode(tooLong);
            Assert.False(r.Ok);
            Assert.Equal(SkillShareCode.KeyTooLong, r.ErrorKey);
        }

        [Fact]
        public void Decode_FlippedPayloadByte_RejectedChecksum()
        {
            string code = SkillShareCode.Encode(SampleDef()).Code;
            byte[] packet = Convert.FromBase64String(code);
            packet[3 + 1 + 4 + 3] ^= 0x40; // 翻转压缩载荷中一个字节
            ShareCodeDecodeResult r = SkillShareCode.Decode(Convert.ToBase64String(packet));
            Assert.False(r.Ok);
            Assert.Equal(SkillShareCode.KeyChecksum, r.ErrorKey);
        }

        [Fact]
        public void Decode_FlippedChecksumByte_RejectedChecksum()
        {
            string code = SkillShareCode.Encode(SampleDef()).Code;
            byte[] packet = Convert.FromBase64String(code);
            packet[packet.Length - 1] ^= 0x01; // 翻转校验和末字节
            ShareCodeDecodeResult r = SkillShareCode.Decode(Convert.ToBase64String(packet));
            Assert.False(r.Ok);
            Assert.Equal(SkillShareCode.KeyChecksum, r.ErrorKey);
        }

        [Fact]
        public void Decode_Truncated_Rejected()
        {
            string code = SkillShareCode.Encode(SampleDef()).Code;
            ShareCodeDecodeResult r = SkillShareCode.Decode(code.Substring(0, code.Length - 6));
            Assert.False(r.Ok);
            Assert.True(r.ErrorKey == SkillShareCode.KeyCorrupt || r.ErrorKey == SkillShareCode.KeyChecksum,
                "截断必须被拒绝（corrupt 或 checksum），实际 " + r.ErrorKey);
        }

        [Fact]
        public void Decode_WrongMagic_RejectedCorrupt()
        {
            byte[] json = Encoding.UTF8.GetBytes("{\"skill_id\":\"dd_m\"}");
            string code = MakeEnvelope(json, SkillShareCode.CurrentCodeVersion);
            byte[] packet = Convert.FromBase64String(code);
            packet[0] = (byte)'X';
            ShareCodeDecodeResult r = SkillShareCode.Decode(Convert.ToBase64String(packet));
            Assert.False(r.Ok);
            Assert.Equal(SkillShareCode.KeyCorrupt, r.ErrorKey);
        }

        [Fact]
        public void Decode_FutureVersion_RejectedWithVersionDetail()
        {
            byte[] json = Encoding.UTF8.GetBytes("{\"skill_id\":\"dd_m\"}");
            string code = MakeEnvelope(json, SkillShareCode.CurrentCodeVersion + 1);
            ShareCodeDecodeResult r = SkillShareCode.Decode(code);
            Assert.False(r.Ok);
            Assert.Equal(SkillShareCode.KeyVersionFuture, r.ErrorKey);
            Assert.Equal((SkillShareCode.CurrentCodeVersion + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), r.Detail);
        }

        [Fact]
        public void Decode_UnknownVersion_Rejected()
        {
            byte[] json = Encoding.UTF8.GetBytes("{\"skill_id\":\"dd_m\"}");
            string code = MakeEnvelope(json, 0);
            ShareCodeDecodeResult r = SkillShareCode.Decode(code);
            Assert.False(r.Ok);
            Assert.Equal(SkillShareCode.KeyVersionUnknown, r.ErrorKey);
        }

        [Fact]
        public void Decode_CurrentVersion_Accepted()
        {
            byte[] json = Encoding.UTF8.GetBytes("{\"skill_id\":\"dd_m\"}");
            string code = MakeEnvelope(json, SkillShareCode.CurrentCodeVersion);
            ShareCodeDecodeResult r = SkillShareCode.Decode(code);
            Assert.True(r.Ok, r.ErrorKey);
            Assert.Equal("dd_m", r.Def.SkillId);
        }

        [Fact]
        public void Decode_InvalidJsonInside_RejectedBadJson()
        {
            byte[] json = Encoding.UTF8.GetBytes("{ not valid json !!!");
            string code = MakeEnvelope(json, SkillShareCode.CurrentCodeVersion);
            ShareCodeDecodeResult r = SkillShareCode.Decode(code);
            Assert.False(r.Ok);
            Assert.Equal(SkillShareCode.KeyBadJson, r.ErrorKey);
        }

        [Fact]
        public void Decode_InflatedLengthMismatch_RejectedCorrupt()
        {
            byte[] json = Encoding.UTF8.GetBytes("{\"skill_id\":\"dd_m\"}");
            string code = MakeEnvelope(json, SkillShareCode.CurrentCodeVersion);
            byte[] packet = Convert.FromBase64String(code);
            int claimed = ((packet[4] << 24) | (packet[5] << 16) | (packet[6] << 8) | packet[7]) + 1;
            packet[4] = (byte)(claimed >> 24);
            packet[5] = (byte)(claimed >> 16);
            packet[6] = (byte)(claimed >> 8);
            packet[7] = (byte)claimed;
            ShareCodeDecodeResult r = SkillShareCode.Decode(Convert.ToBase64String(packet));
            Assert.False(r.Ok);
            Assert.Equal(SkillShareCode.KeyCorrupt, r.ErrorKey);
        }

        [Fact]
        public void Decode_ZipBombGuard_RejectedTooLong()
        {
            // 膨胀炸弹防护：声明的解压后长度超上限直接拒绝（不解压）。
            byte[] json = new byte[SkillShareCode.MaxInflatedBytes + 1];
            string code = MakeEnvelope(json, SkillShareCode.CurrentCodeVersion);
            ShareCodeDecodeResult r = SkillShareCode.Decode(code);
            Assert.False(r.Ok);
            Assert.Equal(SkillShareCode.KeyTooLong, r.ErrorKey);
        }

        // ============================================================================================
        // D. 导入管线口径（与「保存到库」同源双闸；面板用完全相同的调用序列）
        // ============================================================================================

        [Fact]
        public void ImportPipeline_ArchetypeDefPassesBothSaveGates()
        {
            var t = SkillDefV3TemplateSeeds.BuildArchetypes()[0];
            t.Definition.WuhunId = "W01"; // 模板缺省 wuhun_id 为空，编辑器口径 required_wuhun_id 判红（用户选择后才可存）
            ShareCodeDecodeResult dec = SkillShareCode.Decode(SkillShareCode.Encode(t.Definition).Code);
            Assert.True(dec.Ok, dec.ErrorKey);
            // 与 OnSaveToLibrary/OnConfirmShareImport 同口径：编辑器口径（预算注入）→ 治理档口径（LintOptions(RuntimeLimits)）
            SkillDefLintReport report = SkillForgeEditing.LintForEdit(dec.Def, null, null, SkillForgeEditing.BudgetLintOptions());
            Assert.True(report.CanSave, "编辑器口径应放行模板定义");
            SkillDefLintReport customGate = SkillDefV3Lint.LintSingle(dec.Def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits));
            Assert.True(customGate.CanSave, "治理档口径应放行模板定义");
        }

        [Fact]
        public void ImportPipeline_BaselineShapeSkillId_RejectedByGovernanceLintGate()
        {
            // 超钳制拒绝：基线形态 skill_id 在治理档口径判红 → 导入被拦（面板同序列，见源码锁）。
            var t = SkillDefV3TemplateSeeds.BuildArchetypes()[0];
            t.Definition.WuhunId = "W01";
            t.Definition.SkillId = "W01_A03";
            ShareCodeDecodeResult dec = SkillShareCode.Decode(SkillShareCode.Encode(t.Definition).Code);
            Assert.True(dec.Ok, dec.ErrorKey);
            SkillDefLintReport customGate = SkillDefV3Lint.LintSingle(dec.Def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits));
            Assert.False(customGate.CanSave);
            Assert.Contains(customGate.Issues, i =>
                i.Code == SkillDefV3Lint.RSkillIdBaselineShape && i.Severity == SkillDefLintSeverity.Red);
        }

        // ============================================================================================
        // E. 装配点源码锁 + 变异自证（删真实调用点/清方法体实测真红；禁插入注释制造红）
        // ============================================================================================

        private static string CodecSource() { return ReadSource("src", "Core", "SkillShareCode.cs"); }
        private static string PermissionSource() { return ReadSource("src", "Core", "ForgePermission.cs"); }
        private static string PanelSource() { return ReadSource("src", "SkillForgePanel.cs"); }

        [Fact]
        public void CodecLock_EncodeAppendsSha256Checksum()
        {
            string body = StripComments(ExtractMethodBody(CodecSource(), "public static ShareCodeEncodeResult Encode(SkillDefV3 def)"));
            const string find = "Array.Copy(digest, 0, packet, HeaderBytes + deflated.Length, ChecksumBytes);";
            Assert.Contains(find, body);
            string mutated = body.Replace(find, "");
            Assert.DoesNotContain(find, mutated);
        }

        [Fact]
        public void CodecLock_DecodeVerifiesChecksumBeforeInflate()
        {
            string body = StripComments(ExtractMethodBody(CodecSource(), "public static ShareCodeDecodeResult Decode(string code)"));
            const string find = "if (digest[i] != packet[checksumOffset + i])";
            Assert.Contains(find, body);
            const string block = "if (digest[i] != packet[checksumOffset + i])\n                {\n                    return ShareCodeDecodeResult.Failure(KeyChecksum);\n                }";
            string mutated = body.Replace(block, "");
            Assert.DoesNotContain(find, mutated);
            Assert.DoesNotContain("KeyChecksum", mutated);
        }

        [Fact]
        public void CodecLock_DecodeRejectsFutureVersion()
        {
            string body = StripComments(ExtractMethodBody(CodecSource(), "public static ShareCodeDecodeResult Decode(string code)"));
            const string find = "if (version > CurrentCodeVersion)";
            Assert.Contains(find, body);
            string mutated = body.Replace(find, "if (version > 999999)");
            Assert.DoesNotContain(find, mutated);
        }

        [Fact]
        public void PermissionLock_ContradictionFailClosed()
        {
            string body = StripComments(ExtractMethodBody(PermissionSource(),
                "public static ForgePermissionVerdict Evaluate(bool isServer, bool isHost, bool isAdmin, bool serverAllowsPlayerCreate)"));
            const string find = "if (isHost && !isServer)";
            Assert.Contains(find, body);
            string mutated = body.Replace(find, "if (false && isHost && !isServer)");
            Assert.DoesNotContain(find, mutated);
        }

        [Fact]
        public void PanelLock_ExportButtonWired()
        {
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static void BuildRightColumn()"));
            const string find = "onClick.AddListener(OnExportShare)";
            Assert.Contains(find, body);
            string mutated = body.Replace(find, "");
            Assert.DoesNotContain(find, mutated);
        }

        [Fact]
        public void PanelLock_ImportButtonWired()
        {
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static void BuildRightColumn()"));
            const string find = "onClick.AddListener(OnImportShare)";
            Assert.Contains(find, body);
            string mutated = body.Replace(find, "");
            Assert.DoesNotContain(find, mutated);
        }

        [Fact]
        public void PanelLock_SaveToLibraryGated()
        {
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static void OnSaveToLibrary()"));
            const string find = "if (!TryAuthorizeCreation(out denyReasonText))";
            Assert.Contains(find, body);
            string mutated = body.Replace(find, "if (false)");
            Assert.DoesNotContain(find, mutated);
        }

        [Fact]
        public void PanelLock_SaveAsGated()
        {
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static void OnSaveAs()"));
            const string find = "if (!TryAuthorizeCreation(out denyReasonText))";
            Assert.Contains(find, body);
            string mutated = body.Replace(find, "if (false)");
            Assert.DoesNotContain(find, mutated);
        }

        [Fact]
        public void PanelLock_ImportFillsEditorViaTemplateRefreshPath()
        {
            // 导入成功照「改参」路径刷新：AfterEdit → TryRefreshAimPreview（该挂接由 21 波锁钉在
            // AfterEdit 方法体 SharedEntryInvariant）；本片只锚导入 → AfterEdit 的接线与填编辑器序列。
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static void OnConfirmShareImport()"));
            Assert.Contains("s_workbench.ApplyEditorDefinition(def);", body);
            Assert.Contains("ResetHistory();", body);
            Assert.Contains("RefreshEditor();", body);
            const string find = "AfterEdit(def, null);";
            Assert.Contains(find, body);
            string mutated = body.Replace(find, "");
            Assert.DoesNotContain(find, mutated);
        }

        [Fact]
        public void PanelLock_GovernanceGateCalledAtCreation()
        {
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static bool TryAuthorizeCreation(out string denyReasonText)"));
            const string find = "ForgeGovernanceGate.DefaultGate.AllowCreation(playerName, gateDef, out gateReason)";
            Assert.Contains(find, body);
            string mutated = body.Replace(find, "true");
            Assert.DoesNotContain(find, mutated);
        }

        [Fact]
        public void PanelLock_C27BoundsHintWired()
        {
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static string ProbeImportBoundsHint()"));
            const string find = "AimBoundsProbeRegistry.Probe(";
            Assert.Contains(find, body);
            string mutated = body.Replace(find, "AimBoundsVerdict.Ok; var _ =");
            Assert.DoesNotContain(find, mutated);
        }

        [Fact]
        public void PanelLock_C27BoundsHintMergedIntoSuccessText()
        {
            // 15a 回修 MAJ-1：越界提示与成功文案同语句拼接（追加在后），禁止恢复「先单独填提示、
            // 后整段覆盖 import_ok」的旧写法（旧写法越界提示槽永远不可见）。
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static void OnConfirmShareImport()"));
            const string find = "s_shareResult.text = L.F(\"forge_share_import_ok\", def.SkillId) + ProbeImportBoundsHint();";
            Assert.Contains(find, body);
            string mutated = body.Replace(find, "s_shareResult.text = L.F(\"forge_share_import_ok\", def.SkillId);");
            Assert.DoesNotContain(find, mutated);
        }

        [Fact]
        public void PanelLock_ImportDecodeGuardedByTryCatch()
        {
            // 15a 回修 MAJ-2：恶意构造可伪造校验和 + 垃圾 deflate 载荷 → Decode 抛 InvalidDataException。
            // Core 零 catch，异常只在面板点击路径 catch（LogWarning + 结果槽文案，非空非静默，Gate b 口径）。
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static void OnConfirmShareImport()"));
            const string guard = "try\n            {\n                decoded = SkillShareCode.Decode(code);";
            Assert.Contains(guard, body);
            Assert.Contains("catch (Exception", body);
            Assert.Contains("LogWarning(\"[SkillForge] 分享码解码失败：\" + e.Message)", body);
            Assert.Contains("s_shareResult.text = L.T(SkillShareCode.KeyCorrupt);", body);
            string mutated = body.Replace(guard, "decoded = SkillShareCode.Decode(code);");
            Assert.DoesNotContain(guard, mutated);
        }

        [Fact]
        public void PanelLock_ShareOverlayAllButtonsWired()
        {
            // 15a 回修 MIN-1：弹窗五条按钮接线逐条锚定（拆任何一条监听 → 红），含弹窗内执行按钮
            // importBtn → OnConfirmShareImport（闸门变异拆其监听曾被全绿放过，本锁补齐）。
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static void BuildShareOverlay()"));
            var wires = new[]
            {
                "closeBtn.onClick.AddListener(OnCloseShare);",
                "exportBtn.onClick.AddListener(RefreshShareExport);",
                "copyBtn.onClick.AddListener(OnCopyShareCode);",
                "pasteBtn.onClick.AddListener(OnPasteShareCode);",
                "importBtn.onClick.AddListener(OnConfirmShareImport);",
            };
            foreach (string wire in wires)
            {
                Assert.Contains(wire, body);
                string mutated = body.Replace(wire, "");
                Assert.DoesNotContain(wire, mutated);
            }
        }

        [Fact]
        public void PanelLock_ImportDualGateSequence()
        {
            // 15a 回修 MIN-1：导入双闸必须 LintForEdit（编辑器口径，预算注入）在前、LintSingle（自定义库口径）在后；
            // 删任一闸或调换顺序都判红（与 OnSaveToLibrary 同口径序列，管线口径见 D 段测试）。
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static void OnConfirmShareImport()"));
            const string first = "SkillForgeEditing.LintForEdit(def, s_workbench.BaselineSkillIds, s_workbench.CollectLibraryDefs(), SkillForgeEditing.BudgetLintOptions());";
            const string second = "SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits));";
            Assert.Contains(first, body);
            Assert.Contains(second, body);
            int i1 = body.IndexOf(first, StringComparison.Ordinal);
            int i2 = body.IndexOf(second, StringComparison.Ordinal);
            Assert.True(i1 >= 0 && i2 >= 0 && i1 < i2, "导入双闸顺序必须 LintForEdit 在前、LintSingle 在后");
            string mutated = body.Replace(first, "").Replace(second, "");
            Assert.DoesNotContain(first, mutated);
            Assert.DoesNotContain(second, mutated);
        }

        [Fact]
        public void PanelLock_PermissionQuadLiveSymbols()
        {
            // 施工核实符号（反编译在案）：ZNet.instance.IsServer() / Jotunn PlayerIsAdmin / 15a 开关 cfg。
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static bool TryAuthorizeCreation(out string denyReasonText)"));
            Assert.Contains("bool isServer = ZNet.instance != null && ZNet.instance.IsServer();", body);
            Assert.Contains("bool isHost = isServer;", body);
            Assert.Contains("sm.PlayerIsAdmin", body);
            Assert.Contains("SkillGovernanceConfig.HostReviewEnabled", body);
            // 片 5c（H10/M2）翻面：授权判定改为五参重载（第五参 = 源 skill_id 进独特技黑名单）。
            // 锁「源 id 来自编辑区当前定义」+「传给 Evaluate」两半：只改其一必红。
            Assert.Contains("string sourceSkillId = s_workbench != null && s_workbench.EditorDefinition != null", body);
            Assert.Contains("s_workbench.EditorDefinition.SkillId", body);
            const string find = "ForgePermission.Evaluate(isServer, isHost, isAdmin, allowPlayers, sourceSkillId)";
            Assert.Contains(find, body);
            string mutated = body.Replace(find, "ForgePermission.Evaluate(false, false, false, false, sourceSkillId)");
            Assert.DoesNotContain(find, mutated);
        }

        // ============================================================================================
        // F. 15a 二轮回修新增锁（R1 授权闸顺序 / R2 上限单源派生 / R3 ReasonKey 单源 / R5 超长文案可达）
        // ============================================================================================

        // ---------- R1：创造入口授权闸顺序锁（闸先于写盘；搬序变异实测真红） ----------
        // 存在性 Contains 锁挡不住「把闸整体搬到 Save 之后」的绕过（19 把锁全绿、保存仍被绕过）；
        // 按仓库先例（AdminPanelWiringLockTests 位置锁 / 本片导入双闸 IndexOf 顺序锁）补顺序锁。

        private static bool CreationGateBeforeWriteInvariant(string body, string writeSymbol)
        {
            int gate = body.IndexOf("if (!TryAuthorizeCreation(out denyReasonText))", StringComparison.Ordinal);
            int write = body.IndexOf(writeSymbol, StringComparison.Ordinal);
            if (gate < 0 || write < 0) return false;
            return gate < write;
        }

        /// <summary>搬序变异：把授权闸整块挪到写盘调用行之后（模拟「闸搬到 Save 之后」绕过）。</summary>
        private static string MutateGateAfterWrite(string body, string writeSymbol)
        {
            const string gateBlock =
                "string denyReasonText;\n" +
                "            if (!TryAuthorizeCreation(out denyReasonText))\n" +
                "            {\n" +
                "                if (s_lintText != null) SetLintText(denyReasonText);\n" +
                "                return;\n" +
                "            }\n";
            int at = body.IndexOf(gateBlock, StringComparison.Ordinal);
            Assert.True(at >= 0, "授权闸块缺失（源码形态漂移，须同步更新锁锚点）");
            string removed = body.Remove(at, gateBlock.Length);
            int writeAt = removed.IndexOf(writeSymbol, StringComparison.Ordinal);
            Assert.True(writeAt >= 0, "写盘调用缺失：" + writeSymbol);
            int lineEnd = removed.IndexOf('\n', writeAt);
            Assert.True(lineEnd >= 0, "写盘调用行无行尾");
            return removed.Insert(lineEnd + 1, gateBlock);
        }

        [Fact]
        public void PanelLock_SaveToLibraryGateBeforeStoreSave()
        {
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static void OnSaveToLibrary()"));
            const string write = "SkillForgeLibraryStore.Save(def)";
            Assert.True(CreationGateBeforeWriteInvariant(body, write),
                "保存到库：授权闸必须先于 SkillForgeLibraryStore.Save（存在性锁挡不住搬序绕过）");
            string mutated = MutateGateAfterWrite(body, write);
            Assert.False(CreationGateBeforeWriteInvariant(mutated, write),
                "变异（授权闸搬到写盘后）必须被顺序锁判红");
            int gate = mutated.IndexOf("if (!TryAuthorizeCreation(out denyReasonText))", StringComparison.Ordinal);
            int save = mutated.IndexOf(write, StringComparison.Ordinal);
            Assert.True(gate >= 0 && save >= 0 && gate > save, "变异未生效：授权闸仍在写盘之前");
        }

        [Fact]
        public void PanelLock_SaveAsGateBeforeTemplateStoreSave()
        {
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static void OnSaveAs()"));
            const string write = "SkillForgeTemplateStore.Save(template)";
            Assert.True(CreationGateBeforeWriteInvariant(body, write),
                "另存为：授权闸必须先于 SkillForgeTemplateStore.Save（存在性锁挡不住搬序绕过）");
            string mutated = MutateGateAfterWrite(body, write);
            Assert.False(CreationGateBeforeWriteInvariant(mutated, write),
                "变异（授权闸搬到写盘后）必须被顺序锁判红");
            int gate = mutated.IndexOf("if (!TryAuthorizeCreation(out denyReasonText))", StringComparison.Ordinal);
            int save = mutated.IndexOf(write, StringComparison.Ordinal);
            Assert.True(gate >= 0 && save >= 0 && gate > save, "变异未生效：授权闸仍在写盘之前");
        }

        // ---------- R2：16KB 上限单源派生（相等锁 + 源码锁 + 近上限不可压缩往返） ----------

        [Fact]
        public void SizeLimits_DerivedFromRegistryBudget_NoDrift()
        {
            // 字节侧两上限与 14 单定义预算同值（同语义单源）；任一漂移 → 红。
            Assert.Equal(SkillRegistryLimits.MaxDefinitionBytes, SkillShareCode.MaxCanonicalJsonBytes);
            Assert.Equal(SkillRegistryLimits.MaxDefinitionBytes, SkillShareCode.MaxInflatedBytes);
            // 字符上限独立 oracle 推导：最坏包字节 = 预算 + stored 块开销(每 65535 加 5 + 5 收尾余量) + 头 8 + 校验 32；
            // Base64 = 4 × ceil(n/3)（整数上取整 = (n+2)/3）。
            int budget = SkillRegistryLimits.MaxDefinitionBytes;
            int worstPacket = budget + (5 * (1 + budget / 65535) + 5) + 8 + 32;
            int expectedChars = 4 * ((worstPacket + 2) / 3);
            Assert.Equal(SkillShareCode.MaxEncodedChars, expectedChars);
            Assert.True(SkillShareCode.MaxEncodedChars > budget,
                "Base64 字符上限必须大于字节预算（4/3 膨胀）——「同值」口径会误杀合法近上限分享码");
        }

        private static bool SizeLimitsSingleSourceInvariant(string src)
        {
            if (src.Contains("16384")) return false;
            if (!src.Contains("public const int MaxCanonicalJsonBytes = SkillRegistryLimits.MaxDefinitionBytes;")) return false;
            if (!src.Contains("public const int MaxInflatedBytes = SkillRegistryLimits.MaxDefinitionBytes;")) return false;
            if (!src.Contains("public const int MaxEncodedChars = 4 * ((SkillRegistryLimits.MaxDefinitionBytes + DeflateWorstCaseOverheadBytes + HeaderBytes + ChecksumBytes + 2) / 3);")) return false;
            return true;
        }

        [Fact]
        public void CodecLock_SizeLimitsSingleSource()
        {
            string src = StripComments(CodecSource());
            Assert.True(SizeLimitsSingleSourceInvariant(src),
                "三上限必须单源派生自 SkillRegistryLimits.MaxDefinitionBytes，禁独立 16384 字面量");
            // 变异：把规范化 JSON 上限改回独立字面量 → 锁红（自证变异真发生）
            const string find = "public const int MaxCanonicalJsonBytes = SkillRegistryLimits.MaxDefinitionBytes;";
            Assert.Contains(find, src);
            string mutated = src.Replace(find, "public const int MaxCanonicalJsonBytes = 16384;");
            Assert.False(SizeLimitsSingleSourceInvariant(mutated), "变异（恢复独立字面量）必须被锁判红");
            Assert.Contains("MaxCanonicalJsonBytes = 16384;", mutated);
        }

        [Fact]
        public void Encode_NearCapIncompressibleDef_RoundtripsUnderDerivedCharCap()
        {
            // 近上限不可压缩定义：Deflate 几乎不缩，Base64 长度 ≈ 4/3 × 字节 > 字节预算。
            // 旧「字符上限=字节预算同值」口径会在这里误杀（Encode 末道闸 KeyTooLong）；派生上限必须放行。
            // 字母表取 92 个可打印 ASCII（去引号/反斜杠，MiniJson.EscRaw 对其余 ≥0x20 字符零转义），
            // 熵 ≈ 6.52 bit/字符 → 压缩率有数学下界；填充量动态标定到字节预算内，
            // Base64 必超字节预算（判别力由下方 enc.Code.Length > 预算 断言自证）。
            const string alphabet = "!#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[]^_`abcdefghijklmnopqrstuvwxyz{|}~";
            var def = new SkillDefV3
            {
                SkillId = "dd_test_share_cap",
                Name = "近上限",
                DefVersion = SkillDefV3Migrator.CurrentDefVersion,
            };
            // 动态标定：先测空 DisplayDesc 的 JSON 骨架开销，再填到字节预算内（留 64 字节余量）。
            // EscRaw 对字母表字符（≥0x20 且非引号/反斜杠）零转义 → 填 D 字符恰增 D 字节。
            int overhead = new UTF8Encoding(false).GetByteCount(SkillDefV3Json.Serialize(def));
            int target = SkillShareCode.MaxCanonicalJsonBytes - overhead - 64;
            Assert.True(target > 0, "字节预算须大于定义骨架开销");
            var rng = new Random(20261201);
            var sb = new StringBuilder(target);
            for (int i = 0; i < target; i++) sb.Append(alphabet[rng.Next(alphabet.Length)]);
            def.DisplayDesc = sb.ToString();
            string json = SkillDefV3Json.Serialize(def);
            int jsonBytes = new UTF8Encoding(false).GetByteCount(json);
            Assert.True(jsonBytes <= SkillShareCode.MaxCanonicalJsonBytes, "构造的定义须落在字节预算内，实际 " + jsonBytes);
            ShareCodeEncodeResult enc = SkillShareCode.Encode(def);
            Assert.True(enc.Ok, "近上限不可压缩定义必须可编码：" + enc.ErrorKey + "/" + enc.Detail);
            Assert.True(enc.Code.Length > SkillRegistryLimits.MaxDefinitionBytes,
                "本例 Base64 长度须超过字节预算（自证判别力：旧同值上限会误杀），实际 " + enc.Code.Length);
            ShareCodeDecodeResult dec = SkillShareCode.Decode(enc.Code);
            Assert.True(dec.Ok, dec.ErrorKey);
            Assert.Equal(json, SkillDefV3Json.Serialize(dec.Def));
        }

        // ---------- R3：ReasonKey 单源（面板消费 verdict.ReasonKey，禁重复挑键） ----------

        private static bool DenyKeySingleSourceInvariant(string body)
        {
            if (!body.Contains("denyReasonText = L.T(verdict.ReasonKey);")) return false;
            if (body.Contains("denyReasonText = ForgePermission.KeyNoCreate;")) return false;
            if (body.Contains("if (!verdict.CanUse) { denyReasonText = ForgePermission.")) return false;
            if (body.Contains("if (!verdict.CanCreate) { denyReasonText = ForgePermission.")) return false;
            return true;
        }

        [Fact]
        public void PanelLock_DenyKeyConsumesVerdictReasonKey()
        {
            // 15a 二轮 R3：拒绝键单源——面板消费 verdict.ReasonKey（函数内经 L.T 落人话），禁按 CanUse/CanCreate 重复挑键。
            // （catch 兜底与 14 闸 gateReason 回退仍可用 KeyDenied，不属 verdict 挑键，不在禁列。）
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static bool TryAuthorizeCreation(out string denyReasonText)"));
            Assert.True(DenyKeySingleSourceInvariant(body),
                "拒绝键必须消费 verdict.ReasonKey（重复挑键分支会漂移）");
            // 变异：恢复旧重复挑键写法 → 锁红
            const string find = "                if (!verdict.CanUse || !verdict.CanSubmit)\n" +
                "                {\n" +
                "                    denyReasonText = L.T(verdict.ReasonKey);\n" +
                "                    return false;\n" +
                "                }";
            Assert.Contains(find, body);
            string mutated = body.Replace(find,
                "                if (!verdict.CanUse) { denyReasonText = ForgePermission.KeyDenied; return false; }\n" +
                "                if (!verdict.CanCreate) { denyReasonText = ForgePermission.KeyNoCreate; return false; }");
            Assert.False(DenyKeySingleSourceInvariant(mutated), "变异（恢复重复挑键）必须被锁判红");
            Assert.Contains("denyReasonText = ForgePermission.KeyNoCreate;", mutated);
        }

        // ---------- R5：超长文案可达（导入框不限长 + 超长路径 KeyTooLong 人话） ----------

        private static bool ImportFieldNoTruncationInvariant(string body)
        {
            if (body.Contains("characterLimit = SkillShareCode.MaxEncodedChars")) return false;
            if (!body.Contains("field.characterLimit = 0;")) return false;
            return true;
        }

        [Fact]
        public void PanelLock_ImportFieldNotHardTruncated()
        {
            // 15a 二轮 R5：导入框不得按 MaxEncodedChars 硬截断（截断把超长粘贴截成 corrupt，
            // KeyTooLong 专属人话不可达）；characterLimit = 0（TMP_InputField 不限长语义）。
            string body = StripComments(ExtractMethodBody(PanelSource(),
                "private static TMP_InputField BuildShareTextField(RectTransform parent, string name, Vector2 pos, Vector2 size, bool readOnly)"));
            Assert.True(ImportFieldNoTruncationInvariant(body), "导入框必须不限长（超长走 KeyTooLong 人话拒绝）");
            const string find = "field.characterLimit = 0;";
            Assert.Contains(find, body);
            string mutated = body.Replace(find, "field.characterLimit = SkillShareCode.MaxEncodedChars;");
            Assert.False(ImportFieldNoTruncationInvariant(mutated), "变异（恢复硬截断）必须被锁判红");
            Assert.Contains("field.characterLimit = SkillShareCode.MaxEncodedChars;", mutated);
        }

        [Fact]
        public void ShareTooLong_PathReachesKeyTooLongWithDetail()
        {
            // 超长路径文案键：功能侧 Decode 超长 → KeyTooLong（带 Detail 上限值，L.F 落「分享码过长：上限 {0}」）；
            // 装配侧 OnConfirmShareImport 把 !Ok 的 ErrorKey+Detail 路由进 ShareResultText（非整段覆盖）。
            ShareCodeDecodeResult r = SkillShareCode.Decode(new string('A', SkillShareCode.MaxEncodedChars + 1));
            Assert.False(r.Ok);
            Assert.Equal(SkillShareCode.KeyTooLong, r.ErrorKey);
            Assert.Equal(SkillShareCode.MaxEncodedChars.ToString(System.Globalization.CultureInfo.InvariantCulture), r.Detail);
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static void OnConfirmShareImport()"));
            Assert.Contains("s_shareResult.text = ShareResultText(decoded.ErrorKey, decoded.Detail);", body);
        }

        // ============================================================================================
        // G. v3.2 第 6 步（投稿 RPC + 保存即投稿 + P1-4/P2-4 销账 + 下架面板）新增锁
        // ============================================================================================

        [Fact]
        public void Gate_DefaultGateRunsGovernance_RejectsOverLimitAndAllowsClean()
        {
            // 15a 记债④ 销账：DefaultGate 不再是直通，而是 14 写门口径（结构→lint（含积分硬上限红）→limits）
            var savedLimits = SkillGovernanceRules.RuntimeLimits;
            try
            {
                SkillGovernanceRules.RuntimeLimits = SkillGovernanceLimitValues.Defaults.Clone();

                string deny;
                Assert.True(ForgeGovernanceGate.DefaultGate.AllowCreation("尘", GateDef("CUST_GATE_OK", 1f), out deny), "干净定义必须放行");
                Assert.Equal("", deny);

                // [规格同步 · 2026-12-23 积分硬上限] 本用例测的是 Limits 拒收人话（含「上限」）：
                // 去掉伤害块 + 拉高 CD 让剩余积分 ≥ 0，防 lint 红 budget_over 抢先拒收（积分硬上限口径见 BudgetHardCapTests）。
                var over = GateDef("CUST_GATE_OVER", 100f);
                over.Payloads.Clear();
                over.Cd = 300f;
                Assert.False(ForgeGovernanceGate.DefaultGate.AllowCreation("尘", over, out deny), "超限定义必须拒绝");
                Assert.Contains("上限", deny); // ComposeRejectMessage 人话（实测/上限/建议）
            }
            finally
            {
                SkillGovernanceRules.RuntimeLimits = savedLimits;
            }
        }

        private static SkillDefV3 GateDef(string id, float dmgScale)
        {
            var def = new SkillDefV3
            {
                SkillId = id,
                WuhunId = "W01",
                Name = "闸门测试技",
                School = "强攻",
                Kind = SkillDefKind.Active,
                // C 平衡批 C3：零代价压力红门（RZeroCostNoPressure）要求主动定义至少一项代价 ⇒ 探针统一给 CD 5
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f,
                Targeting = SkillTargeting.EnemyCone,
                Delivery = SkillDelivery.Instant,
                DmgScale = dmgScale,
            };
            def.TargetParams["radius"] = "5";
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1";
            return def;
        }

        [Fact]
        public void PanelLock_SaveToLibraryRoutesHostWriteServiceAndClientSubmit()
        {
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static void OnSaveToLibrary()"));
            // 保存即投稿：房主/单人走 14 写服务（治理闸+注册表+本地库），客机走本地保存+投稿 RPC
            Assert.Contains("SkillRegistryWriteService.TryWriteDefinition(def, out reason, out verdict)", body);
            Assert.Contains("SkillRegistrySyncRuntime.SubmitDefinition(def)", body);
            const string localSave = "SkillForgeLibraryStore.Save(def)";
            Assert.Contains(localSave, body);
            int save = body.IndexOf(localSave, StringComparison.Ordinal);
            int submit = body.IndexOf("SkillRegistrySyncRuntime.SubmitDefinition(def)", StringComparison.Ordinal);
            Assert.True(submit > save, "客机路径：先本地保存（作品保留）再投稿");
            // 保存前仍过治理档 lint（P1-4 销账：三处同源，不再 CustomLibrary 硬编码）
            Assert.Contains("SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits))", body);
            Assert.DoesNotContain("SkillDefLintOptions.CustomLibrary", body);
        }

        [Fact]
        public void PanelLock_ImportAndLoadGates_UseGovernanceLintOptions()
        {
            // P1-4 销账：导入门与加载门同走治理档 LintOptions（写门/入池门/编辑器三处同源）
            string import = StripComments(ExtractMethodBody(PanelSource(), "private static void OnConfirmShareImport()"));
            Assert.Contains("SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits)", import);
            Assert.DoesNotContain("SkillDefLintOptions.CustomLibrary", import);

            string panel = StripComments(PanelSource());
            int loadStart = panel.IndexOf("private static void LoadSavedCustoms()", StringComparison.Ordinal);
            Assert.True(loadStart >= 0, "LoadSavedCustoms 不见了");
            string tail = panel.Substring(loadStart, Math.Min(4000, panel.Length - loadStart));
            Assert.Contains("SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits))", tail);
        }

        [Fact]
        public void PanelLock_AdminPanelRemoveButtonWired()
        {
            string admin = StripComments(ReadSource("src", "SkillLibraryAdminPanel.cs"));
            // 按钮挂接 + 只读门禁 + 下架调用点 + 二次确认（防误触）
            Assert.Contains("s_removeBtn.onClick.AddListener(OnClickRemoveSelected)", admin);
            // S4（全面工坊化 · 波 0）：只读判定从「只拦 Baseline」改为单源 `IsReadOnlyKind`（基线 + 内置）。
            // 语义只加强不削弱：原来被拦的那一类仍被拦，新增「内置随包库条目也不可改」——后者若漏拦，
            // 点内置行会去 SkillForgeLibraryStore.Find（用户库 miss）或写到同 id 用户条目上（影子副本）。
            Assert.Contains("if (SkillLibraryViewRules.IsReadOnlyKind(e.Kind)) return;", admin);
            Assert.Contains("SkillRegistrySyncRuntime.CommitServerRemove(e.SkillId, out reason)", admin);
            Assert.Contains("再点一次确认移除", admin);
            // 移除按钮与启用/禁用同区（RightX 详情列），只读来源（基线/内置）才隐藏
            Assert.Contains("s_removeBtn.gameObject.SetActive(!isBaseline)", admin);
        }

        [Fact]
        public void WriteService_P2P4AuditResultUsesEnumNames()
        {
            // P2-4 销账：写服务审计 result 字段 = 枚举名（可机读），与投稿 RPC 同口径
            string service = StripComments(ReadSource("src", "SkillRegistryWriteService.cs"));
            Assert.Contains("SkillCastFailure.RateLimited.ToString()", service);
            Assert.Contains("SkillCastFailure.RegistryRejected.ToString()", service);
            // 旧字面量 result 不得回流（op 名 "write_rate_limited"/"write_rejected" 保留，与 result 分离）
            Assert.DoesNotContain("\"rate_limited\",", service);
            Assert.DoesNotContain("\"rejected\",", service);
        }

        [Fact]
        public void FailureCodeComments_NoteProductionConsumers()
        {
            // P2-4 记债① 销账口径：三码注释明写生产消费点（枚举注释本身是契约面）
            string rules = ReadSource("src", "Core", "SkillCastFailureRules.cs");
            Assert.Contains("投稿 RPC 限速回执 + 写服务审计", rules);
            Assert.Contains("传送同意审计 SkillTeleportRuntime", rules);
            Assert.Contains("投稿 RPC 拒绝回执", rules);
        }

        // ============================================================================================
        // H. 18b 收口：技能码导入端到端接线锁（解码→双闸→填编辑器→保存→投稿/写门；存在性+顺序+变异自证）
        // ============================================================================================

        private static bool OrderInvariant(string body, string first, string second)
        {
            int i1 = body.IndexOf(first, StringComparison.Ordinal);
            int i2 = body.IndexOf(second, StringComparison.Ordinal);
            return i1 >= 0 && i2 >= 0 && i1 < i2;
        }

        [Fact]
        public void ImportToGovernanceChain_ArchetypeDef_AcceptedEndToEnd()
        {
            // 端到端 xUnit 可测面：解码 → 编辑器双闸 → 治理档 lint → 14 治理闸判定（保存即投稿写门口径 Evaluate）全绿。
            // 面板装配顺序另由 PanelLock_ImportChainDecodeThenDualGatesThenFillEditor 锁；写门入册面（ZNet/落盘）
            // 不可测归端内验收清单。
            var t = SkillDefV3TemplateSeeds.BuildArchetypes()[0];
            t.Definition.WuhunId = "W01";
            ShareCodeDecodeResult dec = SkillShareCode.Decode(SkillShareCode.Encode(t.Definition).Code);
            Assert.True(dec.Ok, dec.ErrorKey);
            Assert.True(SkillForgeEditing.LintForEdit(dec.Def, null, null, SkillForgeEditing.BudgetLintOptions()).CanSave,
                "编辑器双闸 lint 预检（黄非拦截；含预算黄线）应放行模板定义");
            Assert.True(SkillDefV3Lint.LintSingle(dec.Def,
                SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits)).CanSave,
                "治理档 lint 应放行模板定义");
            var verdict = SkillGovernanceRules.Evaluate(dec.Def, 0, SkillGovernanceLimitValues.Defaults.Clone());
            Assert.True(verdict.Accepted, "14 治理闸（保存即投稿写门口径）应受理：" + SkillGovernanceRules.ComposeRejectMessage(verdict));
        }

        [Fact]
        public void ImportToGovernanceChain_BaselineShapeId_RejectedAtGovernanceVerdict()
        {
            // 端到端反例：基线形态 skill_id 在治理档 lint 已红；即便前闸放行，保存即投稿的写门 Evaluate 也会拒。
            var t = SkillDefV3TemplateSeeds.BuildArchetypes()[0];
            t.Definition.WuhunId = "W01";
            t.Definition.SkillId = "W01_A03";
            ShareCodeDecodeResult dec = SkillShareCode.Decode(SkillShareCode.Encode(t.Definition).Code);
            Assert.True(dec.Ok, dec.ErrorKey);
            Assert.False(SkillDefV3Lint.LintSingle(dec.Def,
                SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits)).CanSave,
                "治理档 lint 应拦基线形态 id（导入双闸第二闸）");
            var verdict = SkillGovernanceRules.Evaluate(dec.Def, 0, SkillGovernanceLimitValues.Defaults.Clone());
            Assert.False(verdict.Accepted, "写门口径治理闸必须拒（保存即投稿不可绕过）");
        }

        [Fact]
        public void PanelLock_ImportChainDecodeThenDualGatesThenFillEditor()
        {
            // 15a 导入链路顺序锁：解码 → 双闸（编辑器口径→治理档口径）→ 填编辑器；导入只填编辑器不落地
            // （落盘符号禁出现在导入链路——落盘归保存即投稿）。
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static void OnConfirmShareImport()"));
            const string decode = "decoded = SkillShareCode.Decode(code);";
            const string editorGate = "SkillForgeEditing.LintForEdit(def, s_workbench.BaselineSkillIds, s_workbench.CollectLibraryDefs(), SkillForgeEditing.BudgetLintOptions());";
            const string governanceGate = "SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits));";
            const string fill = "s_workbench.ApplyEditorDefinition(def);";
            Assert.Contains(decode, body);
            Assert.True(OrderInvariant(body, decode, editorGate), "解码必须先于编辑器口径闸");
            Assert.True(OrderInvariant(body, editorGate, governanceGate), "编辑器口径闸必须先于治理档口径闸");
            Assert.True(OrderInvariant(body, governanceGate, fill), "治理档口径闸必须先于填编辑器");
            Assert.DoesNotContain("TryWriteDefinition", body);
            Assert.DoesNotContain("SubmitDefinition", body);
            Assert.DoesNotContain("SkillForgeLibraryStore.Save", body);
            string mutated = body.Replace(fill, "");
            Assert.DoesNotContain(fill, mutated); // 自证变异真发生
            Assert.False(OrderInvariant(mutated, governanceGate, fill),
                "变异（删填编辑器调用）必须破坏顺序锁，否则顺序锁对 fill 无判别力");
        }

        [Fact]
        public void PanelLock_SaveChainGovernanceLintBeforeWriteOrSubmit()
        {
            // 保存即投稿顺序锁：治理档 lint（自定义库口径）必须先于写门调用与客机本地保存；
            // 写门/投稿符号存在性与客机「先保存后投稿」由 G 段锁继续兜底。
            string body = StripComments(ExtractMethodBody(PanelSource(), "private static void OnSaveToLibrary()"));
            const string governanceGate = "SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits));";
            const string write = "SkillRegistryWriteService.TryWriteDefinition(def, out reason, out verdict)";
            const string localSave = "SkillForgeLibraryStore.Save(def)";
            Assert.Contains(governanceGate, body);
            Assert.True(OrderInvariant(body, governanceGate, write), "治理档 lint 必须先于写服务（房主/单人路径）");
            Assert.True(OrderInvariant(body, governanceGate, localSave), "治理档 lint 必须先于客机本地保存");
            string mutated = body.Replace(governanceGate, "");
            Assert.DoesNotContain(governanceGate, mutated); // 自证变异真发生
            Assert.False(OrderInvariant(mutated, governanceGate, write),
                "变异（删治理档 lint 调用）必须破坏顺序锁，否则顺序锁对治理档 lint 无判别力");
        }

        [Fact]
        public void RuntimeLock_SubmitHandlerReusesWritePipelineSingleSource()
        {
            // 投稿 RPC 服务器侧必须复用写门核心管线（限速+治理闸+入册+本地库写回单源），
            // 禁在 handler 里另起一份 Evaluate/CommitServerWrite 分叉实现（同语义两处各写）。
            string body = StripComments(ExtractMethodBody(
                ReadSource("src", "SkillRegistrySyncRuntime.cs"),
                "private static void HandleSubmitRequest(long sender, ZPackage pkg)"));
            const string pipeline = "var result = SkillRegistryWriteService.TryWriteThroughGovernance(def, ref window, limits);";
            Assert.Contains(pipeline, body);
            Assert.DoesNotContain("SkillGovernanceRules.Evaluate(", body);
            Assert.DoesNotContain("CommitServerWrite(def)", body);
            string mutated = body.Replace(pipeline, "SkillRegistrySyncRuntime.CommitServerWrite(def);");
            Assert.DoesNotContain(pipeline, mutated); // 自证变异真发生
            Assert.Contains("CommitServerWrite(def)", mutated);
            // 变异判红自证：分叉版必须不再同时满足锁的三条判据（含单源管线+无直接 Evaluate+无直接入册），
            // 否则本锁对「投稿 handler 分叉直写入册」无判别力。
            bool lockHolds = mutated.Contains(pipeline, StringComparison.Ordinal)
                && !mutated.Contains("SkillGovernanceRules.Evaluate(", StringComparison.Ordinal)
                && !mutated.Contains("CommitServerWrite(def)", StringComparison.Ordinal);
            Assert.False(lockHolds, "变异（投稿 handler 分叉直写 CommitServerWrite）必须被同一组锁判据判红");
        }

        [Fact]
        public void WriteService_PipelineGovernanceBeforeCommit()
        {
            // 写门核心管线顺序锁：治理闸判定必须先于入册（CommitServerWrite）；搬序变异必须被锁判红。
            string body = StripComments(ExtractMethodBody(
                ReadSource("src", "SkillRegistryWriteService.cs"),
                "public static WritePipelineResult TryWriteThroughGovernance("));
            const string evaluate = "result.Verdict = SkillGovernanceRules.Evaluate(def, existingCount, limits);";
            const string commit = "if (!SkillRegistrySyncRuntime.CommitServerWrite(def))";
            Assert.True(OrderInvariant(body, evaluate, commit), "治理闸必须先行，入册在后");
            string mutated = body.Replace(evaluate, "");
            Assert.DoesNotContain(evaluate, mutated); // 自证变异真发生
            Assert.False(OrderInvariant(mutated, evaluate, commit),
                "变异（删治理闸判定）必须破坏顺序锁，否则顺序锁对 evaluate 无判别力");
        }

        // ============================================================================================
        // 助手
        // ============================================================================================

        private static SkillDefV3 SampleDef()
        {
            return new SkillDefV3
            {
                SkillId = "dd_test_share_sample",
                Name = "样例分享",
                DefVersion = SkillDefV3Migrator.CurrentDefVersion,
            };
        }

        /// <summary>测试信封 oracle（与 SkillShareCode 布局同构：Magic|Version|JsonLen|Deflate|SHA256(Deflate)）。</summary>
        private static string MakeEnvelope(byte[] jsonBytes, int version)
        {
            byte[] deflated;
            using (var ms = new MemoryStream())
            {
                using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, true))
                {
                    ds.Write(jsonBytes, 0, jsonBytes.Length);
                }
                deflated = ms.ToArray();
            }
            byte[] digest;
            using (var sha = SHA256.Create())
            {
                digest = sha.ComputeHash(deflated);
            }
            var packet = new byte[3 + 1 + 4 + deflated.Length + 32];
            packet[0] = (byte)'D';
            packet[1] = (byte)'S';
            packet[2] = (byte)'C';
            packet[3] = (byte)version;
            packet[4] = (byte)(jsonBytes.Length >> 24);
            packet[5] = (byte)(jsonBytes.Length >> 16);
            packet[6] = (byte)(jsonBytes.Length >> 8);
            packet[7] = (byte)jsonBytes.Length;
            Array.Copy(deflated, 0, packet, 8, deflated.Length);
            Array.Copy(digest, 0, packet, 8 + deflated.Length, 32);
            return Convert.ToBase64String(packet);
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
