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
    /// 工单「魂环背包图标白底 PNG + 年份染色管线」。
    /// 背景：环类物品原无 PNG 图标，走程序化回退。本单新增 `data/Icons/ring.png`（白/灰度环图真源），
    /// 代码按 `MonsterYear.TierColor(year)` 六档年份色逐像素乘 RGB 染色，同时覆盖未封存环与封存环。
    /// Unity 纹理生成部分（Texture2D.LoadImage / GetPixels32 / Sprite.Create）无法离线单测，
    /// 这里只测可离线验证的复合缓存键（纯 Core）与源码锁（宿主接线 / 门禁计数）。
    /// </summary>
    public sealed class IconTintRulesTests
    {
        // ---------- 1. 复合缓存键（纯 Core，离线可测） ----------

        [Fact]
        public void TintedCacheKey_DistinguishesSixTierColors()
        {
            // 六档年份色 RGB（真源 MonsterYear.TierColor，见 src/MonsterYear.cs）必须映射到 6 个互不相同的复合缓存键；
            // 否则同键不同档位会串色（缓存键碰撞）。
            var keys = new HashSet<string>(StringComparer.Ordinal);
            Assert.True(keys.Add(IconKeyRules.TintedCacheKey("ring", 0.92f, 0.92f, 0.92f)));   // <100 近白
            Assert.True(keys.Add(IconKeyRules.TintedCacheKey("ring", 0.98f, 0.85f, 0.25f)));   // <1000 金
            Assert.True(keys.Add(IconKeyRules.TintedCacheKey("ring", 0.75f, 0.4f, 1f)));       // <10000 紫
            Assert.True(keys.Add(IconKeyRules.TintedCacheKey("ring", 0.35f, 0.35f, 0.4f)));    // <100000 墨黑
            Assert.True(keys.Add(IconKeyRules.TintedCacheKey("ring", 1f, 0.3f, 0.3f)));        // <1000000 深红
            Assert.True(keys.Add(IconKeyRules.TintedCacheKey("ring", 0.85f, 0.63f, 0.28f)));   // >=100万 古铜金亮色变体
        }

        [Fact]
        public void TintedCacheKey_StableAndKeyPrefixed_AndNullForInvalidKey()
        {
            string a = IconKeyRules.TintedCacheKey("ring", 0.92f, 0.92f, 0.92f);
            string b = IconKeyRules.TintedCacheKey("ring", 0.92f, 0.92f, 0.92f);
            Assert.Equal(a, b);                                      // 同输入 → 同键（可命中缓存）
            Assert.StartsWith("ring#", a, StringComparison.Ordinal); // 键名是前缀，便于排查
            Assert.NotEqual(a, IconKeyRules.TintedCacheKey("bottle_once", 0.92f, 0.92f, 0.92f)); // 不同键不串缓存
            Assert.Null(IconKeyRules.TintedCacheKey("Ring", 0.92f, 0.92f, 0.92f));
            Assert.Null(IconKeyRules.TintedCacheKey(null, 0.92f, 0.92f, 0.92f));
            Assert.Null(IconKeyRules.TintedCacheKey("../x", 0.92f, 0.92f, 0.92f));
        }

        // ---------- 2. 源码锁：宿主接线与门禁计数 ----------

        [Fact]
        public void SourceLock_SoulRingSingleSourceIconRebuildKeepsSealedFallback()
        {
            string src = StripComments(ReadSource("src", "SoulRing.cs"));

            // 跨重登琥珀化修复（2026-12）把图标三元收进单源重建函数 TryRebuildItemVisual：
            // 未封存环与封存环都走染色入口（键统一 "ring"，尘裁决 2026-12-01 共用染色图），
            // 封存环缺图时仍回退 CreateSealedRingIcon（fallback 保持各自程序化样式）；
            // 两生成点（DropRingItem / TryPackageGroundRing）不再内联拼装（禁两处语义）。
            string body = ExtractMethodBody(src, "public static bool TryRebuildItemVisual(");
            Assert.Equal(2, CountOf(body, "ProcAssets.ResolveTinted(\"ring\", tier"));
            Assert.Contains("Color tier = MonsterYear.TierColor(ringData.Year);", body);
            Assert.Contains("? ProcAssets.ResolveTinted(\"ring\", tier, () => ProcAssets.CreateSealedRingIcon(tier))", body);
            Assert.Contains(": ProcAssets.ResolveTinted(\"ring\", tier, () => ProcAssets.CreateIcon(false, tier))", body);
            Assert.DoesNotContain("Resolve(\"ring\",", src);
            Assert.DoesNotContain("Resolve(\"ring_sealed\",", src);
            // 封存环 fallback 仍是 CreateSealedRingIcon（缺图时程序化封存样式不丢），且 sealed 分支在前
            Assert.Contains("CreateSealedRingIcon(tier))", body);
            int sealedAt = body.IndexOf("CreateSealedRingIcon(tier))", StringComparison.Ordinal);
            int rawAt = body.IndexOf("CreateIcon(false, tier))", StringComparison.Ordinal);
            Assert.True(sealedAt >= 0 && rawAt > sealedAt, "sealed 分支必须对应 CreateSealedRingIcon fallback");
            // 两个生成点委托单源（不再内联 CloneByFields/m_icons）
            Assert.Contains("TryRebuildItemVisual(data);", ExtractMethodBody(src, "public static ItemDrop DropRingItem("));
            Assert.Contains("TryRebuildItemVisual(sealedItem);", ExtractMethodBody(src, "public static bool TryPackageGroundRing("));
        }

        [Fact]
        public void SourceLock_ConsoleCommandsDdRingDelegatesToSingleSourceRebuild()
        {
            string src = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string body = ExtractMethodBody(src, "private static void DdRing(");
            // 跨重登琥珀化修复：DdRing 的内联图标拼装收进单源重建函数（禁两处语义）
            Assert.Contains("SoulRing.TryRebuildItemVisual(item);", body);
            Assert.DoesNotContain("ResolveTinted(", body);
            Assert.DoesNotContain("m_icons", body);
        }

        [Fact]
        public void SourceLock_JotunnItemsPrefabDefaultRingUsesTintedGoldOthersResolve()
        {
            // 裁决②（flash 闸门 2026-12-01）：prefab 默认图恢复有色——存档载入时 m_shared 由 prefab 重建、
            // 全仓无载入后重挂 m_icons 路径，故 Ring 默认图必须走染色金色而非白灰 PNG（波前即金色程序化图，维持有色语义）。
            // 其余种类（Bone/容器/SealedRing）保持原 Resolve 路径。
            // 2026-12-02 移锁：图标三元的宿主从 Build 搬到共享数据配置单源 ConfigureItemPrefabShared
            //（提前注册路径也必须产出同一份 m_icons，否则两条路径的 prefab 图标会分叉），
            // 因此本锁改抽新函数，并额外钉死 Build 与提前注册路径都委托给它（防「抽了没人用」）。
            string body = ExtractMethodBody(ReadSource("src", "JotunnItems.cs"), "private static void ConfigureItemPrefabShared(");
            string norm = NormalizeWhitespace(body);

            // 同一三元表达式：Ring → ResolveTinted 金色；其余 → Resolve(IconKeyFor)
            Assert.Contains("kind == DdItemKind.Ring ? ProcAssets.ResolveTinted(\"ring\", iconCol", norm);
            Assert.Contains(": ProcAssets.Resolve(IconKeyFor(kind)", norm);

            // 两条构建路径必须共用这一个单源函数
            string build = ExtractMethodBody(ReadSource("src", "JotunnItems.cs"), "private static GameObject Build(");
            Assert.Contains("ConfigureItemPrefabShared(clone, display, kind);", build);
            Assert.Contains("ConfigureItemPrefabShared(existing, display, kind);", ExtractMethodBody(ReadSource("src", "JotunnItems.cs"), "private static GameObject UpgradeItem("));
            Assert.Contains("ConfigureItemPrefabShared(clone, display, kind);", ExtractMethodBody(ReadSource("src", "JotunnItems.cs"), "private static GameObject BareRegisterOne("));
        }

        [Fact]
        public void SourceLock_ResolveTintedMultipliesRgbAndPreservesAlpha()
        {
            // advisory 批修（对抗找茬 M-B/M-C/M-E）：原子串存在性锁可被「删像素循环+针串塞字符串字面量」（M-B，
            // StripComments 保留字符串内容）、「* 255f)→* 0f) 全黑」（M-C）、「c.a→c.a*0 全透明」（M-E）穿过。
            // 升级：先剔字符串字面量内容（M-B 失效），再白空格归一后钉整段像素赋值全表达式（M-C/M-E 失效）。
            string body = StripStringLiterals(ExtractMethodBody(ReadSource("src", "ProcAssets.cs"), "public static Sprite ResolveTinted("));
            string norm = NormalizeWhitespace(body);

            // 逐像素乘 tint RGB（灰度明暗层次保留）+ alpha 直通，全表达式（外层 * 255f) 与 c.a); 均钉死）
            Assert.Contains("px[i] = new Color32( (byte)Mathf.RoundToInt(Mathf.Clamp01((c.r / 255f) * tint.r) * 255f), (byte)Mathf.RoundToInt(Mathf.Clamp01((c.g / 255f) * tint.g) * 255f), (byte)Mathf.RoundToInt(Mathf.Clamp01((c.b / 255f) * tint.b) * 255f), c.a);", norm);
            // 图标 alpha 只来自 PNG，tint.alpha 绝不参与
            Assert.DoesNotContain("tint.a", body);
        }

        [Fact]
        public void SourceLock_ResolveTintedUsesSeparateCacheNotSingleKeyCache()
        {
            string body = StripStringLiterals(ExtractMethodBody(ReadSource("src", "ProcAssets.cs"), "public static Sprite ResolveTinted("));

            Assert.Contains("s_tintedSprites", body);
            // 染色路径绝不读写单键缓存 s_iconSprites（否则污染 Resolve/TryGetIconSource 语义）
            Assert.DoesNotContain("s_iconSprites", body);
            // MAJOR-1 修（对抗找茬 2026-12-01）：原锁只断言字典存在，变异 cacheKey = iconKey（六档共用单缓存→首档色串所有年份）全绿。
            // 钉复合键接线三点全表达式：键构造（完整实参+分号）→ 读缓存（TryGetValue 实参）→ 写缓存（索引器实参），任一点改单键必红。
            Assert.Contains("string cacheKey = IconKeyRules.TintedCacheKey(iconKey, tint.r, tint.g, tint.b);", body);
            Assert.Contains("s_tintedSprites.TryGetValue(cacheKey, out cached)", body);
            Assert.Contains("s_tintedSprites[cacheKey] = sprite;", body);
        }

        [Fact]
        public void SourceLock_BuildAndCheckScriptsExpectSeventyOneIcons()
        {
            // 2026-12-16（HUD buff 图标 57 键扩展）：IconCatalog.IconKeys 14 → 71（14 物品 + 46 属性 + 6 SE + 5 机制），
            // build.ps1 / check.ps1 的硬编码键数同步 14 → 71（防脚本解析与真源脱节）。
            string build = ReadSource("dev", "build.ps1");
            string check = ReadSource("dev", "check.ps1");
            Assert.Contains("$iconNames.Count -ne 71", build);
            Assert.Contains("$iconNames.Count -ne 71", check);
        }

        [Fact]
        public void SourceLock_RegressionF29AssertsRingPng()
        {
            string reg = ReadSource("dev", "regression.ps1");
            // f29 逐键断言列表含 ring，且夹在 bottle_reusable 与 food_meal_blood_sausage 之间（与 IconCatalog 顺序一致）
            Assert.Contains("'bottle_reusable','ring','food_meal_blood_sausage'", reg);
            // 染色链断言（对抗找茬 advisory 2026-12-01）：prefab 默认图必须命中染色纹理名 dd_icon_ring_tint
            // （真源 ProcAssets.ResolveTinted：tex.name = "dd_icon_" + iconKey + "_tint"），封死「src=png 绿但染色链坏掉回退程序化图」盲区。
            Assert.Contains("prefab DdSoulRing icon=dd_icon_ring_tint", reg);
        }

        [Fact]
        public void SourceLock_TierColorSixTiersMatchHardcodedTriplets()
        {
            // 防盲绿：TintedCacheKey_DistinguishesSixTierColors 里的六档 RGB 是手抄副本，
            // 这里从 MonsterYear.cs 源码读 TierColor 方法体，抽出 6 个 new Color(r,g,b) 与手抄值逐档相等锁。
            string body = ExtractMethodBody(ReadSource("src", "MonsterYear.cs"), "public static Color TierColor(int year)");

            var matches = System.Text.RegularExpressions.Regex.Matches(body, @"new Color\(([^)]*)\)");
            Assert.Equal(6, matches.Count);

            var expected = new[]
            {
                (0.92f, 0.92f, 0.92f),   // <100 近白
                (0.98f, 0.85f, 0.25f),   // <1000 金
                (0.75f, 0.4f, 1f),       // <10000 紫
                (0.35f, 0.35f, 0.4f),    // <100000 墨黑
                (1f, 0.3f, 0.3f),        // <1000000 深红
                (0.85f, 0.63f, 0.28f),   // >=100万 古铜金亮色变体（保本体 #A96F16 色相；2026-12-24 尘拍板）
            };

            for (int i = 0; i < matches.Count; i++)
            {
                string[] parts = matches[i].Groups[1].Value.Split(',');
                Assert.True(parts.Length == 3, "TierColor 第 " + (i + 1) + " 档应为 3 参 new Color(r,g,b)");
                Assert.Equal(expected[i].Item1, ParseFloatLiteral(parts[0]));
                Assert.Equal(expected[i].Item2, ParseFloatLiteral(parts[1]));
                Assert.Equal(expected[i].Item3, ParseFloatLiteral(parts[2]));
            }
        }

        // ---------- helpers ----------

        private static string ExtractMethodBody(string text, string signature)
        {
            // 本文件的历史前提必须原样保留：靶面先剔注释（注释里写同样字样不得满足/穿透锁）。
            // 花括号配对单源在 tests/SourceLockKit.cs（跳过字符串/注释/char 字面量）。
            return SourceLockKit.ExtractMethodBody(StripComments(text), signature);
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        /// <summary>
        /// 剔字符串/字符字面量内容（保留引号壳）：防「删真实实现、把针串塞进字符串字面量」假绿
        /// （对抗找茬 M-B：StripComments 保留字符串内容，子串锁可被字面量满足）。
        /// 支持普通字符串（反斜杠转义）、逐字字符串（@""，"" 转义）与字符字面量。
        /// 仅供针串本身不含字符串字面量的锁使用（含 "ring" 等字面量针串的锁勿用，会误伤）。
        /// </summary>
        private static string StripStringLiterals(string text)
        {
            var sb = new StringBuilder(text.Length);
            int i = 0;
            int n = text.Length;
            while (i < n)
            {
                char c = text[i];
                if (c == '@' && i + 1 < n && text[i + 1] == '"')
                {
                    sb.Append("@\"\"");
                    i += 2;
                    while (i < n)
                    {
                        if (text[i] == '"')
                        {
                            if (i + 1 < n && text[i + 1] == '"') { i += 2; continue; }
                            i++;
                            break;
                        }
                        i++;
                    }
                }
                else if (c == '"' || c == '\'')
                {
                    char q = c;
                    sb.Append(q);
                    sb.Append(q);
                    i++;
                    while (i < n)
                    {
                        if (text[i] == '\\' && i + 1 < n) { i += 2; continue; }
                        if (text[i] == q) { i++; break; }
                        i++;
                    }
                }
                else
                {
                    sb.Append(c);
                    i++;
                }
            }
            return sb.ToString();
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

        private static int CountOf(string text, string needle)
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

        private static float ParseFloatLiteral(string literal)
        {
            string t = literal.Trim().TrimEnd('f', 'F');
            return float.Parse(t, System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>白空格归一：连续空白折叠为单空格并首尾去空，用于跨行三元表达式做连续串断言。</summary>
        private static string NormalizeWhitespace(string text)
        {
            var sb = new StringBuilder(text.Length);
            bool inWs = false;
            foreach (char c in text)
            {
                if (char.IsWhiteSpace(c))
                {
                    if (!inWs) { sb.Append(' '); inWs = true; }
                }
                else
                {
                    sb.Append(c);
                    inWs = false;
                }
            }
            return sb.ToString().Trim();
        }
    }
}
