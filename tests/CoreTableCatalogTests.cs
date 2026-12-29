using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 四张核心数据表白名单唯一真源：顺序固定（进房指纹按此顺序拼接，重排即改变哈希）、
    // 恰好 4 张且与 FourCsvSourceData 默认文件名 / HandshakeValidator 指纹基准完全对齐。
    public sealed class CoreTableCatalogTests
    {
        [Fact]
        public void CoreTableFiles_HasExactlyFourTables_InFixedOrder()
        {
            Assert.Equal(4, CoreTableCatalog.CoreTableFiles.Length);
            Assert.Equal("wuhun.csv", CoreTableCatalog.CoreTableFiles[0]);
            Assert.Equal("active_skill_defs.csv", CoreTableCatalog.CoreTableFiles[1]);
            Assert.Equal("passive_skill_defs.csv", CoreTableCatalog.CoreTableFiles[2]);
            Assert.Equal("skill_presentation.csv", CoreTableCatalog.CoreTableFiles[3]);
        }

        [Fact]
        public void CoreTableFiles_AreDistinctTrimmedAndLowercase()
        {
            var seen = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (string name in CoreTableCatalog.CoreTableFiles)
            {
                Assert.True(seen.Add(name), "白名单出现重复表名: " + name);
                Assert.Equal(name, name.Trim());
                Assert.Equal(name, name.ToLowerInvariant());
            }
        }

        [Fact]
        public void FourCsvSourceData_DefaultFileNames_AlignWithCoreTableCatalog()
        {
            var source = new FourCsvSourceData();

            Assert.Equal(CoreTableCatalog.CoreTableFiles[0], source.WuhunFileName);
            Assert.Equal(CoreTableCatalog.CoreTableFiles[1], source.ActiveFileName);
            Assert.Equal(CoreTableCatalog.CoreTableFiles[2], source.PassiveFileName);
            Assert.Equal(CoreTableCatalog.CoreTableFiles[3], source.PresentationFileName);
        }
    }
}
