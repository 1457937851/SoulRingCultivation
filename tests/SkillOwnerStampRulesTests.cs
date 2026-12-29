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
    /// D26（2026-12-17）：「仅自己拿」的写入/同步/字段面 xUnit 锁。
    ///
    /// 锁面：
    ///   ① <see cref="SkillOwnerStampRules"/>：新建盖章 / 已有保留原 owner（含空）/ 投稿覆写护栏；
    ///   ② SkillDefV3 owner_id 条件序列化（缺省无键、设值往返、键序 over_absorb_year → owner_id → passive_condition）；
    ///   ③ 元数据/标签/归属/访问器/面板跳过渲染（不进 HiddenFields）；
    ///   ④ 复制为自定义（ApplyCustomIdentity 盖复制者 owner、不继承源 owner、旧两参兼容）；
    ///   ⑤ 注册表文档编解码（带 owner_id 往返一致、老 JSON 无键读成空）；
    ///   ⑥ 写门/投稿/面板/过滤接线源码锁（服务器权威、不信任载荷 owner_id）。
    /// </summary>
    // P7：本类调 SkillForgeCopyAsCustom.ApplyCustomIdentity ⇒ 会读静态注入点 ShortCodeProvider；
    // 与临时改写该注入点的测试同放 StaticRuntimeState 串行（同 MaxRingsParameterizationTests 先例）。
    [Collection("StaticRuntimeState")]
    public sealed class SkillOwnerStampRulesTests
    {
        // ============================================================================================
        // 一、SkillOwnerStampRules
        // ============================================================================================

        [Fact]
        public void Resolve_NewDefinition_StampsActor()
        {
            Assert.Equal("1001", SkillOwnerStampRules.Resolve(false, null, "1001"));
            Assert.Equal("1001", SkillOwnerStampRules.Resolve(false, "", "1001"));
        }

        [Fact]
        public void Resolve_ExistingDefinition_KeepsExistingOwner()
        {
            Assert.Equal("1001", SkillOwnerStampRules.Resolve(true, "1001", "2002"));
            // 老共享定义（空 owner）不被房主启停改成房主独占
            Assert.Equal("", SkillOwnerStampRules.Resolve(true, "", "1001"));
            Assert.Equal("", SkillOwnerStampRules.Resolve(true, null, "1001"));
        }

        [Fact]
        public void CanSubmitOverwrite_OnlyBlocksOthersOwnedDefinition()
        {
            Assert.True(SkillOwnerStampRules.CanSubmitOverwrite(false, null, "1001"));
            Assert.True(SkillOwnerStampRules.CanSubmitOverwrite(true, "", "1001"));        // 老共享定义可覆盖（owner 保持空）
            Assert.True(SkillOwnerStampRules.CanSubmitOverwrite(true, "1001", "1001"));    // 本人的定义可更新
            Assert.False(SkillOwnerStampRules.CanSubmitOverwrite(true, "1001", "2002"));   // 别人的带 owner 定义拒
            Assert.False(SkillOwnerStampRules.CanSubmitOverwrite(true, "1001", ""));
            Assert.False(string.IsNullOrEmpty(SkillOwnerStampRules.EmptyOwnerRejectZh));
            Assert.False(string.IsNullOrEmpty(SkillOwnerStampRules.OtherOwnerRejectZh));
        }

        // ============================================================================================
        // 二、owner_id 条件序列化 + 键序
        // ============================================================================================

        [Fact]
        public void Serialize_DefaultOmitsOwnerIdKey_EmptyOwnerMatchesLegacyBytes()
        {
            var a = new SkillDefV3 { SkillId = "dd_custom_def", Name = "缺省" };
            var b = new SkillDefV3 { SkillId = "dd_custom_def", Name = "缺省", OwnerId = "" };
            string json = SkillDefV3Json.Serialize(a);
            Assert.DoesNotContain("\"owner_id\":", json);
            Assert.Equal(json, SkillDefV3Json.Serialize(b));
            Assert.Equal(SkillDefV3Hash.ComputeSha256(a), SkillDefV3Hash.ComputeSha256(b));
        }

        [Fact]
        public void Serialize_NonEmptyOwner_WritesKey_RoundTrips_AndChangesHash()
        {
            var def = new SkillDefV3 { SkillId = "dd_custom_owned", Name = "有主", OwnerId = "7384920183746501923" };
            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"owner_id\":\"7384920183746501923\"", json);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.Equal("7384920183746501923", back.OwnerId);
            Assert.Equal(json, SkillDefV3Json.Serialize(back));
            Assert.Equal(SkillDefV3Hash.ComputeSha256(def), SkillDefV3Hash.ComputeSha256(back));

            var empty = new SkillDefV3 { SkillId = "dd_custom_owned", Name = "有主" };
            Assert.NotEqual(SkillDefV3Hash.ComputeSha256(empty), SkillDefV3Hash.ComputeSha256(def));
        }

        [Fact]
        public void LegacyJson_WithoutOwnerKey_ReadsEmptyOwner()
        {
            const string json = "{\"skill_id\":\"dd_custom_old\",\"name\":\"老定义\"}";
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out def, out error), error);
            Assert.Equal("", def.OwnerId);
        }

        [Fact]
        public void TopLevelFieldNames_OwnerIdBetweenOverAbsorbYearAndPassiveCondition()
        {
            IReadOnlyList<string> names = SkillDefFieldMetaTable.TopLevelFieldNames;
            int idxOver = IndexOf(names, "over_absorb_year");
            int idxOwner = IndexOf(names, "owner_id");
            int idxPassive = IndexOf(names, "passive_condition");
            Assert.True(idxOver >= 0 && idxOwner == idxOver + 1 && idxPassive == idxOwner + 1);
            Assert.True(SkillDefFieldMetaTable.IsConditionalTopLevel("owner_id"));
            Assert.True(SkillDefFieldMetaTable.TryGet("owner_id", out SkillDefFieldMeta meta));
            Assert.Equal(SkillDefValueType.String, meta.ValueType);
            Assert.Equal("", meta.Default);
            Assert.Equal(SkillDefControlKind.Text, meta.ControlKind);
        }

        // ============================================================================================
        // 三、元数据/标签/归属/访问器/面板
        // ============================================================================================

        [Fact]
        public void Labels_Homes_Accessors_CoverOwnerId()
        {
            Assert.Equal("设计者", SkillForgeFieldLabels.Field("owner_id"));
            Assert.Equal(SkillForgeFieldHome.IdentityGroup, SkillForgeFieldHomes.HomeOf("owner_id"));
            Assert.Empty(SkillForgeFieldHomes.UnassignedOf(SkillDefFieldMetaTable.TopLevelFieldNames));

            var def = new SkillDefV3();
            Assert.Equal("", SkillForgeFieldAccess.GetValue(def, "owner_id"));
            Assert.True(SkillForgeFieldAccess.SetValue(def, "owner_id", "4242"));
            Assert.Equal("4242", SkillForgeFieldAccess.GetValue(def, "owner_id"));
            Assert.Equal("4242", def.OwnerId);
        }

        [Fact]
        public void OwnerId_NotHiddenField_PanelSkipsRenderingLikeAuthor()
        {
            Assert.False(SkillForgeFieldLayering.IsHiddenInUi("owner_id"));
            Assert.False(SkillForgeFieldLayering.IsReadOnlyDisplay("owner_id"));
            string panel = ReadSource("src/SkillForgePanel.cs");
            Assert.Contains("if (string.Equals(field, \"owner_id\", StringComparison.Ordinal)) continue;", panel);
        }

        // ============================================================================================
        // 四、复制为自定义
        // ============================================================================================

        [Fact]
        public void ApplyCustomIdentity_StampsCopier_DoesNotInheritSourceOwner()
        {
            SkillDefV3 def = SkillDefV3TemplateSeeds.BuildArchetypes()[0].Definition;
            def.SkillId = "dd_custom_src";
            def.Enabled = true;
            def.FixedRing = 2;
            def.OwnerId = "9999";

            SkillForgeCopyAsCustom.ApplyCustomIdentity(def, null, "1001");
            Assert.Equal("1001", def.OwnerId);
            Assert.Equal(2, def.FixedRing);   // 复制不清 fixed_ring（尘已拍板）

            // 旧两参调用兼容，且不继承源 owner
            SkillDefV3 def2 = SkillDefV3TemplateSeeds.BuildArchetypes()[0].Definition;
            def2.SkillId = "dd_custom_src2";
            def2.OwnerId = "9999";
            SkillForgeCopyAsCustom.ApplyCustomIdentity(def2, null);
            Assert.Equal("", def2.OwnerId);
        }

        // ============================================================================================
        // 五、注册表文档编解码
        // ============================================================================================

        [Fact]
        public void RegistryDocument_RoundTripsOwnerId_AndLegacyWithoutKeyReadsEmpty()
        {
            var owned = new SkillDefV3 { SkillId = "dd_custom_doc_owned", Name = "有主", OwnerId = "1001" };
            var legacy = new SkillDefV3 { SkillId = "dd_custom_doc_legacy", Name = "共享" };
            string doc = SkillRegistryDocumentCodec.Serialize(1, new[] { owned, legacy });

            int defVersion;
            List<SkillDefV3> defs;
            string error;
            Assert.True(SkillRegistryDocumentCodec.TryParse(doc, out defVersion, out defs, out error), error);
            Assert.Equal(2, defs.Count);
            Assert.Equal("1001", defs[0].OwnerId);
            Assert.Equal("", defs[1].OwnerId);

            // 老 JSON（根本没有 owner_id 键）读成空
            const string oldDoc = "{\"def_version\":1,\"version\":1,\"skills\":[{\"skill_id\":\"dd_custom_doc_old\",\"name\":\"老\"}]}";
            Assert.True(SkillRegistryDocumentCodec.TryParse(oldDoc, out defVersion, out defs, out error), error);
            Assert.Single(defs);
            Assert.Equal("", defs[0].OwnerId);
        }

        // ============================================================================================
        // 六、接线源码锁（服务器权威 / 过滤点 / 零新增 catch）
        // ============================================================================================

        [Fact]
        public void SourceLock_GrantFilterWiredInCustomEntriesOf()
        {
            string skillSystem = ReadSource("src/SkillSystem.cs");
            Assert.Contains("SkillOwnerGrantRules.FilterForOwner(mine, SkillOwnerIdentity.LocalOwnerId())", skillSystem);
            string catalog = ReadSource("src/Core/SkillCatalog.cs");
            Assert.Contains("(def.OwnerId ?? \"\") + \"|\" + def.WuhunId", catalog);
            string lint = ReadSource("src/Core/SkillDefV3Lint.cs");
            Assert.Contains("(def.OwnerId ?? \"\") + \"|\" + (def.WuhunId ?? \"\")", lint);
        }

        [Fact]
        public void SourceLock_WriteGateStampsOwnerBeforeGovernance()
        {
            string src = ReadSource("src/SkillRegistryWriteService.cs");
            int stampIdx = src.IndexOf("SkillOwnerStampRules.Resolve(", StringComparison.Ordinal);
            int gateIdx = src.IndexOf("TryWriteThroughGovernance(def, ref s_writeWindow, limits)", StringComparison.Ordinal);
            Assert.True(stampIdx > 0 && gateIdx > stampIdx, "owner 盖章必须在治理闸/入册之前");
            Assert.Contains("TryGetServerDefinitionOwner(def.SkillId, out existingOwnerId)", src);
            Assert.Contains("SkillOwnerIdentity.LocalOwnerId()", src);
        }

        [Fact]
        public void SourceLock_SubmitStampsFromPeerIdentity_RejectsOthersOwner()
        {
            string src = ReadSource("src/SkillRegistrySyncRuntime.cs");
            int start = src.IndexOf("private static void HandleSubmitRequest(", StringComparison.Ordinal);
            Assert.True(start > 0);
            int end = src.IndexOf("private static void SendSubmitRejected(", start, StringComparison.Ordinal);
            string body = src.Substring(start, end - start);
            Assert.Contains("SkillOwnerIdentity.PeerOwnerId(peer)", body);
            Assert.Contains("SkillOwnerStampRules.CanSubmitOverwrite(", body);
            Assert.Contains("SkillOwnerStampRules.Resolve(", body);
            // 不能把载荷里的 owner_id 当权威直接采信：body 里不得出现 = def.OwnerId 的读取（只允许一处赋值落盘盖章）
            Assert.DoesNotContain("= def.OwnerId", body);
            Assert.Equal(1, CountOccurrences(body, "def.OwnerId"));
        }

        [Fact]
        public void SourceLock_PanelCopyAndClientSaveStampOwner()
        {
            string panel = ReadSource("src/SkillForgePanel.cs");
            Assert.Contains("SkillForgeCopyAsCustom.ApplyCustomIdentity(copy, CollectExistingSkillIds(), SkillOwnerIdentity.LocalOwnerId())", panel);
            Assert.Contains("def.OwnerId = localOwnerId;", panel);
            int saveIdx = panel.IndexOf("def.OwnerId = localOwnerId;", StringComparison.Ordinal);
            int storeIdx = panel.IndexOf("SkillForgeLibraryStore.Save(def)", saveIdx, StringComparison.Ordinal);
            Assert.True(saveIdx > 0 && storeIdx > saveIdx, "客机本地存前必须先盖本机 owner");
        }

        [Fact]
        public void NewOwnerFiles_HaveZeroCatch()
        {
            string[] files = { "src/Core/SkillOwnerGrantRules.cs", "src/Core/SkillOwnerStampRules.cs", "src/SkillOwnerIdentity.cs" };
            foreach (string f in files)
            {
                string code = SourceLockKit.StripComments(ReadSource(f));
                Assert.DoesNotContain("catch", code);
            }
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static int CountOccurrences(string text, string needle)
        {
            int n = 0;
            int idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                n++;
                idx += needle.Length;
            }
            return n;
        }

        private static int IndexOf(IReadOnlyList<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
