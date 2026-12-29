using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>05c2 片：定义库文件安全 IO（原子写 / 损坏备份读）xUnit 契约。</summary>
    public sealed class SkillForgeLibraryFileTests : IDisposable
    {
        private static readonly Encoding s_utf8 = new UTF8Encoding(false);
        private readonly string _dir;
        private readonly string _path;

        public SkillForgeLibraryFileTests()
        {
            _dir = Path.Combine(Path.GetTempPath(), "douluo_skillforge_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _path = Path.Combine(_dir, "com.douluodalu.skillforge.json");
        }

        public void Dispose()
        {
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch (Exception) { }
        }

        private static SkillDefV3 Def(string id, string name)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = id, Name = name };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1";
            return def;
        }

        [Fact]
        public void AtomicWrite_NewFile_WritesContent_NoTmpLeft()
        {
            SkillForgeLibraryFile.AtomicWrite(_path, "hello", s_utf8);
            Assert.Equal("hello", File.ReadAllText(_path, s_utf8));
            Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        }

        [Fact]
        public void AtomicWrite_ExistingFile_ReplacesContent_NoTmpLeft()
        {
            File.WriteAllText(_path, "old", s_utf8);
            SkillForgeLibraryFile.AtomicWrite(_path, "new", s_utf8);
            Assert.Equal("new", File.ReadAllText(_path, s_utf8));
            Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        }

        [Fact]
        public void AtomicWrite_ExistingFile_IsAllOrNothing_NotTruncated()
        {
            // 旧内容完整替换为完整新内容（不存在截断中间态：读到的要么旧要么新，绝不半截）
            string old = SkillForgeLibraryCodec.Serialize(new List<SkillDefV3> { Def("CUST_A", "甲") });
            string fresh = SkillForgeLibraryCodec.Serialize(new List<SkillDefV3> { Def("CUST_A", "甲"), Def("CUST_B", "乙") });
            File.WriteAllText(_path, old, s_utf8);

            SkillForgeLibraryFile.AtomicWrite(_path, fresh, s_utf8);

            List<SkillDefV3> defs;
            string error;
            Assert.True(SkillForgeLibraryFile.TryLoad(_path, s_utf8, out defs, out error));
            Assert.Equal(2, defs.Count); // 要么旧(1)要么新(2)，绝不半截(解析失败)
        }

        [Fact]
        public void TryLoad_MissingFile_EmptyLibrary()
        {
            List<SkillDefV3> defs;
            string error;
            Assert.True(SkillForgeLibraryFile.TryLoad(_path, s_utf8, out defs, out error));
            Assert.Empty(defs);
            Assert.Null(error);
        }

        [Fact]
        public void TryLoad_ValidFile_LoadsDefinitions()
        {
            string json = SkillForgeLibraryCodec.Serialize(new List<SkillDefV3> { Def("CUST_A", "甲") });
            File.WriteAllText(_path, json, s_utf8);

            List<SkillDefV3> defs;
            string error;
            Assert.True(SkillForgeLibraryFile.TryLoad(_path, s_utf8, out defs, out error));
            Assert.Single(defs);
            Assert.Equal("CUST_A", defs[0].SkillId);
        }

        [Fact]
        public void TryLoad_CorruptFile_BacksUpToBak_DoesNotLoseOldBytes()
        {
            string corrupt = "{\"skills\":[{\"broken";
            File.WriteAllText(_path, corrupt, s_utf8);

            List<SkillDefV3> defs;
            string error;
            Assert.False(SkillForgeLibraryFile.TryLoad(_path, s_utf8, out defs, out error));
            Assert.Null(defs);

            // 旧字节保留在 .bak（不丢旧库）
            string bak = _path + ".bak";
            Assert.True(File.Exists(bak));
            Assert.Equal(corrupt, File.ReadAllText(bak, s_utf8));
            // 原文件未被动（仍损坏）
            Assert.Equal(corrupt, File.ReadAllText(_path, s_utf8));
        }
    }
}
