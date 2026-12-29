using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 旋转法阵随包素材 15 键唯一真源（data/Vfx）：骨架 4 键（含 2026-12-22 自身法阵 skeleton_self）
    // + 元素徽章 5 键 + 瞬时范围纹样 2 键 + 元素纹层 4 键。
    // 纯 Core 无 Unity 引用，可离线跑；键顺序与 build.ps1 / check.ps1 / GateTool 互审强绑定。
    public sealed class VfxCatalogTests
    {
        [Fact]
        public void VfxKeys_HasExactlyFifteenKeys_InFixedOrder()
        {
            // [规格同步 · 2026-12-22 自身法阵] 14 → 15：末尾追加 skeleton_self（support 预设 → SelfCircle）；前 14 键顺序不变。
            Assert.Equal(15, VfxCatalog.ExpectedKeyCount);
            Assert.Equal(new[]
            {
                "skeleton_zone", "skeleton_trap", "skeleton_channel",
                "emblem_fire", "emblem_frost", "emblem_lightning", "emblem_poison", "emblem_neutral",
                "skeleton_line", "skeleton_cone",
                "element_fire", "element_frost", "element_lightning", "element_poison",
                "skeleton_self"
            }, VfxCatalog.VfxKeys);
            Assert.Equal(VfxCatalog.ExpectedKeyCount, VfxCatalog.VfxKeys.Length);
        }

        // 键集与 data/Vfx 目录下 png 双向零差集：每个键都有 png、目录里不许有清单外游离 png、张数恰 15。
        [Fact]
        public void VfxKeys_AllHavePngFiles_AndVfxDirHasExactlyFifteenPngs()
        {
            string vfxDir = System.IO.Path.Combine(RepoRoot(), "data", "Vfx");
            Assert.True(System.IO.Directory.Exists(vfxDir), "缺少 data/Vfx 目录: " + vfxDir);

            var catalogSet = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
            foreach (string key in VfxCatalog.VfxKeys)
            {
                Assert.True(catalogSet.Add(key), "法阵素材键重复: " + key);
                string file = System.IO.Path.Combine(vfxDir, key + ".png");
                Assert.True(System.IO.File.Exists(file), "缺少法阵素材文件: " + file);
                byte[] head = new byte[8];
                using (var fs = System.IO.File.OpenRead(file))
                {
                    Assert.Equal(8, fs.Read(head, 0, 8));
                }
                // PNG 魔数 89 50 4E 47 0D 0A 1A 0A
                Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, head);
            }

            string[] pngs = System.IO.Directory.GetFiles(vfxDir, "*.png");
            // [规格同步 · 2026-12-22 自身法阵] 14 → 15（+ skeleton_self.png）。
            Assert.Equal(15, pngs.Length);
            Assert.Equal(15, VfxCatalog.VfxKeys.Length);
            foreach (string p in pngs)
            {
                string name = System.IO.Path.GetFileNameWithoutExtension(p);
                Assert.Contains(name, catalogSet);   // 目录里不许有「不在真源清单里」的游离 png
            }
        }

        [Fact]
        public void VfxKeys_AreDistinctTrimmedLowercaseAndValid()
        {
            var seen = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
            foreach (string key in VfxCatalog.VfxKeys)
            {
                Assert.True(seen.Add(key), "法阵素材键重复: " + key);
                Assert.Equal(key, key.Trim());
                Assert.Equal(key, key.ToLowerInvariant());
                Assert.True(VfxCatalog.IsValidKey(key), "法阵素材键不合法: " + key);
                Assert.True(VfxCatalog.Contains(key));
            }
            Assert.False(VfxCatalog.Contains("not_a_key"));
            Assert.False(VfxCatalog.Contains(null));
        }

        [Fact]
        public void IsValidKey_RejectsTraversalUppercaseEmptyAndTooLong()
        {
            Assert.False(VfxCatalog.IsValidKey("../etc/passwd"));
            Assert.False(VfxCatalog.IsValidKey("skeleton_zone/../x"));
            Assert.False(VfxCatalog.IsValidKey("Skeleton_Zone"));
            Assert.False(VfxCatalog.IsValidKey("SKELETON_ZONE"));
            Assert.False(VfxCatalog.IsValidKey(""));
            Assert.False(VfxCatalog.IsValidKey(null));
            Assert.False(VfxCatalog.IsValidKey("a b"));
            Assert.False(VfxCatalog.IsValidKey(new string('a', 65)));

            Assert.True(VfxCatalog.IsValidKey("skeleton_zone"));
            Assert.True(VfxCatalog.IsValidKey("skeleton_line"));
            Assert.True(VfxCatalog.IsValidKey("skeleton_cone"));
            Assert.True(VfxCatalog.IsValidKey("element_fire"));
            Assert.True(VfxCatalog.IsValidKey("emblem_neutral"));
            Assert.True(VfxCatalog.IsValidKey("skeleton_self")); // 2026-12-22 自身法阵
            Assert.True(VfxCatalog.IsValidKey(new string('a', 64)));
        }

        [Fact]
        public void RelativePath_JoinsVfxSubdir_AndNullsForInvalid()
        {
            Assert.Equal("Vfx/skeleton_zone.png", VfxCatalog.RelativePath("skeleton_zone"));
            Assert.Equal("Vfx/skeleton_line.png", VfxCatalog.RelativePath("skeleton_line"));
            Assert.Equal("Vfx/skeleton_cone.png", VfxCatalog.RelativePath("skeleton_cone"));
            Assert.Equal("Vfx/element_lightning.png", VfxCatalog.RelativePath("element_lightning"));
            Assert.Equal("Vfx/emblem_neutral.png", VfxCatalog.RelativePath("emblem_neutral"));
            Assert.Equal("Vfx/skeleton_self.png", VfxCatalog.RelativePath("skeleton_self"));
            Assert.Null(VfxCatalog.RelativePath("../x"));
            Assert.Null(VfxCatalog.RelativePath(""));
            Assert.Null(VfxCatalog.RelativePath(null));
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
        }
    }
}
