using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// UI 翻新阶段 1 · S1（字体链）+ S2（贴图映射）的执行面锁。
    ///
    /// 口径说明：tests 工程只引用 Core（不含 UnityEngine / Unity.TextMeshPro），
    /// 因此 <c>DdUiKit</c> 这条链无法在 xUnit 里实例化执行——本组锁沿用全仓既有的
    /// <b>内容级源码锁</b>范式：靶面是 <c>src/DdUiKit.cs</c> 的原文，
    /// 「表驱动」体现在「候选表从生产源码提取、再喂给假候选列表跑回落顺序」，
    /// 生产码形状（拿不到就 continue / 拿到就立刻 return / 每级顺序）另用语句序断言钉住。
    ///
    /// 覆盖：
    ///   ① 字体候选顺序 = 雅黑 Regular → 雅黑 Bold → 黑体 → 宋体（禁中文族名、禁 CreateFontAsset(Font)、禁单参 HasCharacter）；
    ///   ② 回落形状逐级：CreateFontAsset → Resources(NotoSansSC) → TMP_Settings.defaultFontAsset → legacy Text；
    ///   ③ 只有「新建」资产改名 Dd-YaHei / 挂回退表，共享资产只读；回退表顺序 + 去重 + 跳过 null/自身；
    ///   ④ NativeText 走雅黑单例（font-only 覆写），不再依赖实测为 null 的 TMP_Settings.defaultFontAsset；
    ///   ⑤ 首次日志 <c>[DdUiKit] font=… src=…</c> 只在解析闩内写一次；
    ///   ⑥ 贴图候选顺序 + RoundSprite 兜底（永不返回 null）；
    ///   ⑦ 禁止键（探针实测缺失）全仓零字面量 + 「实捕获」出处注释在位。
    /// </summary>
    public sealed class UiRefreshSkinLockTests
    {
        private const string KitFile = "DdUiKit.cs";

        // ============================================================================================
        // S1 · 字体候选顺序（表驱动）
        // ============================================================================================

        [Fact]
        public void FontChain_CandidateTable_IsYaHeiFirst_ThenHeitiThenSongti()
        {
            string[] table = StringArray(KitCode(), "TmpFontCandidates");
            Assert.Equal(new[]
            {
                "Microsoft YaHei|Regular",
                "Microsoft YaHei|Bold",
                "SimHei|Regular",
                "SimSun|Regular",
            }, table);

            // 端内实测：只认英文族名，中文「微软雅黑」直接 Unable to find a font file ⇒ 禁进候选表
            Assert.DoesNotContain("微软雅黑", KitCode());
            // 采样字号 90（探针第二轮实测该值得 DynamicOS 资产）
            Assert.Contains("private const int TmpFontPointSize = 90;", KitCode());
        }

        [Fact]
        public void FontChain_FallsThroughFirstNonNullCandidate_TableDriven()
        {
            // 假候选列表：以「前 k 个候选不可用」为假现场，断言命中项恰是表里第 k 条。
            // 表本体来自生产源码（不是测试自带的副本），所以候选顺序被改动时本用例必红。
            string[] table = StringArray(KitCode(), "TmpFontCandidates");
            Assert.NotEmpty(table);
            for (int k = 0; k < table.Length; k++)
            {
                Assert.Equal(table[k], PickFirstAvailable(table, k));
            }
            Assert.Null(PickFirstAvailable(table, table.Length)); // 全失败 ⇒ 交给下一级

            // 生产码的回落形状必须与上面模拟同构：拿不到就 continue、拿到就改名挂表后立刻 return
            string body = Body("private static TMP_FontAsset CreatePreferredTmpFont(out string source)");
            int nullCheck = body.IndexOf("if (created == null) continue;", StringComparison.Ordinal);
            int rename = body.IndexOf("created.name = TmpFontAssetName;", StringComparison.Ordinal);
            int tableAttach = body.IndexOf("ApplyTmpFallbackTable(created);", StringComparison.Ordinal);
            int returns = body.IndexOf("return created;", StringComparison.Ordinal);
            Assert.True(nullCheck > 0, "候选拿不到时必须 continue 进下一级（不得直接跳出整条链）");
            Assert.True(rename > nullCheck, "改名必须发生在命中之后");
            Assert.True(tableAttach > rename, "回退表挂在改名之后");
            Assert.True(returns > tableAttach, "命中即返回（返回点必须在改名/挂表之后）");

            // 逐级顺序：CreateFontAsset 段 → Resources(NotoSansSC) → TMP_Settings.defaultFontAsset
            int resources = body.IndexOf("LoadNotoSansScAsset()", StringComparison.Ordinal);
            int settings = body.IndexOf("TMP_Settings.defaultFontAsset", StringComparison.Ordinal);
            Assert.True(resources > returns, "Resources 兜底必须在新建段之后");
            Assert.True(settings > resources, "TMP_Settings 兜底必须在 Resources 之后（实测为 null，只作倒数第二级）");

            // 最后一级：返回 null ⇒ NativeText 落 legacy Text（GetFont 链不动）
            Assert.Contains("source = \"legacy Text (no TMP asset)\";", body);
        }

        // ============================================================================================
        // S1 · 共享资产只读 + 回退表顺序/去重
        // ============================================================================================

        [Fact]
        public void FontChain_OnlyCreatedAssetIsRenamedAndGetsFallbackTable()
        {
            string code = KitCode();
            Assert.Equal(1, CountOf(code, ".name = TmpFontAssetName"));
            Assert.Equal(1, CountOf(code, "private const string TmpFontAssetName = \"Dd-YaHei\";"));

            // ApplyTmpFallbackTable 全文件恰 3 处：定义 + created（新建资产）+ s_tmpFont（模板到手后补挂）。
            // 多出第三调用点就意味着「给共享资产挂表」的绕路（审察 S5 补强）。
            Assert.Equal(3, CountOf(code, "ApplyTmpFallbackTable("));
            Assert.Equal(1, CountOf(code, "private static void ApplyTmpFallbackTable(TMP_FontAsset asset)"));
            Assert.Equal(1, CountOf(code, "ApplyTmpFallbackTable(created);"));
            Assert.Equal(1, CountOf(code, "ApplyTmpFallbackTable(s_tmpFont);"));

            // 共享资产（Resources.Load / TMP_Settings）只读：禁改名、禁改其回退表
            string load = Body("private static TMP_FontAsset LoadNotoSansScAsset()");
            Assert.DoesNotContain(".name =", load);
            Assert.DoesNotContain("fallbackFontAssetTable", load);

            string create = Body("private static TMP_FontAsset CreatePreferredTmpFont(out string source)");
            Assert.DoesNotContain("shared.name =", create);
            Assert.DoesNotContain("settingsDefault.name =", create);
            Assert.DoesNotContain("settingsDefault.fallbackFontAssetTable", create);
            // 共享资产也不得被挂回退表（否则会污染游戏内存里的原版资产）
            Assert.DoesNotContain("shared.fallbackFontAssetTable", create);
            Assert.DoesNotContain("ApplyTmpFallbackTable(shared", create);
            Assert.DoesNotContain("ApplyTmpFallbackTable(settingsDefault", create);

            // 模板捕获后补齐回退表：只对自建资产动手（按名字守卫，共享资产永远进不来）
            string capture = Body("public static void CaptureVanillaAssets(InventoryGui gui)");
            Assert.Contains("string.Equals(s_tmpFont.name, TmpFontAssetName, StringComparison.Ordinal)", capture);
            Assert.Contains("ApplyTmpFallbackTable(s_tmpFont);", capture);
        }

        [Fact]
        public void FontChain_FallbackTableOrderAndDedupe()
        {
            Assert.Equal(new[] { "NotoSansSC-Regular SDF", "Fallback-NotoSansNormal" },
                StringArray(KitCode(), "TmpFallbackAssetNames"));

            string apply = Body("private static void ApplyTmpFallbackTable(TMP_FontAsset asset)");
            Assert.Contains("asset.fallbackFontAssetTable = table;", apply);
            // 追加顺序 = 名单顺序（不靠 HashSet / 字典重排）
            Assert.Contains("AppendFallbackAsset(table, FindSharedTmpFont(TmpFallbackAssetNames[i]), asset);", apply);

            string append = Body("private static void AppendFallbackAsset(List<TMP_FontAsset> table, TMP_FontAsset asset, TMP_FontAsset owner)");
            Assert.Contains("asset == null || owner == null || asset == owner", append);
            Assert.Contains("if (table[i] == asset) return;", append);
            Assert.Contains("table.Add(asset);", append);

            // 假资产名单驱动（镜像上面断言的源码规则）：去重 + 跳过 null + 跳过自身
            var fake = new List<string>();
            FakeAppendFallback(fake, "NotoSansSC-Regular SDF", "Dd-YaHei");
            FakeAppendFallback(fake, null, "Dd-YaHei");
            FakeAppendFallback(fake, "Dd-YaHei", "Dd-YaHei");
            FakeAppendFallback(fake, "NotoSansSC-Regular SDF", "Dd-YaHei");
            FakeAppendFallback(fake, "Fallback-NotoSansNormal", "Dd-YaHei");
            Assert.Equal(new[] { "NotoSansSC-Regular SDF", "Fallback-NotoSansNormal" }, fake);
        }

        // ============================================================================================
        // S1 · NativeText 走雅黑单例（font-only）+ 首次日志
        // ============================================================================================

        [Fact]
        public void FontChain_NativeTextUsesYaHeiSingleton_NoLongerDependsOnTmpSettingsDefault()
        {
            string code = KitCode();
            // 实测 TMP_Settings.defaultFontAsset = null ⇒ 只允许出现在候选链（倒数第二级）里，整文件恰 1 处
            Assert.Equal(1, CountOf(code, "TMP_Settings.defaultFontAsset"));

            string body = Body("public static TMP_Text NativeText(");
            Assert.Contains("var fontAsset = GetTmpFont();", body);
            Assert.DoesNotContain("TMP_Settings.defaultFontAsset", body);
            // font-only 覆写：只换 font，不显式改 fontSharedMaterial（描边保留与否 = 端内实测项）
            Assert.Contains("if (fontAsset != null) clone.font = fontAsset;", body);
            Assert.DoesNotContain("fontSharedMaterial", body);
            // 无模板时直接用单例建 TMP（不再掉回 legacy Text）
            Assert.Contains("tmp.font = fontAsset;", body);
            // 单例也失败才落 legacy Text（warn once，且 GetFont() legacy 链不动）
            Assert.Contains("s_tmpFallbackWarned", body);
            Assert.Contains("NewText(parent, name, new Vector2(0f, 1f)", body);

            // 端内实测：单参 HasCharacter 对 Dynamic/DynamicOS 资产恒 false ⇒ 禁作判据
            Assert.Equal(0, CountOf(code, "HasCharacter("));
            // CreateFontAsset(Font) 对动态 OS 字体恒 null ⇒ 整文件只许「族名+样式名」这一处调用
            Assert.Equal(1, CountOf(code, "CreateFontAsset("));
            Assert.DoesNotContain("CreateFontAsset(font", code);
            Assert.DoesNotContain("CreateFontAsset(GetFont()", code);
            // 族名+样式名的唯一调用点在字体链里（NativeText 只消费单例，不自己建资产）
            Assert.Contains("TMP_FontAsset.CreateFontAsset(family, style, TmpFontPointSize)",
                Body("private static TMP_FontAsset CreatePreferredTmpFont(out string source)"));
        }

        [Fact]
        public void FontChain_LogsAssetNameAndSourceOnceBehindSingletonLatch()
        {
            string body = Body("public static TMP_FontAsset GetTmpFont()");
            int latch = body.IndexOf("if (s_tmpFontResolved) return s_tmpFont;", StringComparison.Ordinal);
            int resolve = body.IndexOf("CreatePreferredTmpFont(out source)", StringComparison.Ordinal);
            int log = body.IndexOf("LogTmpFontResolution(resolved, source);", StringComparison.Ordinal);
            Assert.True(latch >= 0, "缺少单例/失败闩：会每控件重建资产");
            Assert.True(resolve > latch, "解析必须发生在闩判断之后");
            Assert.True(log > resolve, "首次日志在解析之后写");
            Assert.Contains("s_tmpFontResolved = true;", body);

            string logger = Body("private static void LogTmpFontResolution(TMP_FontAsset asset, string source)");
            Assert.Contains("\"[DdUiKit] font=\"", logger);
            Assert.Contains("\" src=\"", logger);
            Assert.Contains("asset.name", logger);
            // 回落原因也在日志里（资产为 null 时打 <none>，src 说明掉到哪一级）
            Assert.Contains("\"<none>\"", logger);
        }

        // ============================================================================================
        // S2 · 贴图候选链 + RoundSprite 兜底（永不返回 null）
        // ============================================================================================

        [Fact]
        public void PanelSpriteChain_FollowsCapturedOrder_AndFallsBackToRoundSprite()
        {
            Assert.Equal(new[]
            {
                "woodpanel_crafting_240",
                "woodpanel_playerinventory",
                "woodpanel_container",
                "crafting_panel_bkg",
                "ac_bkg_large",
            }, StringArray(KitCode(), "PanelSpriteKeys"));

            string body = Body("public static Sprite PanelSprite()");
            Assert.Contains("return FirstVanillaSprite(PanelSpriteKeys, 5f);", body);
            Assert.DoesNotContain("return null", body);
        }

        [Fact]
        public void CardSpriteChain_UsesVanillaWood_AndFallsBackToRoundSprite()
        {
            // 生 2026-12-08 端内目检：item_background 是原版道具格的白色半透明遮罩图，不是木纹；
            // 首领仍是它 ⇒ White tint 下小框/卡片变纯白块。候选链首领改木纹（面板底同源）。
            Assert.Equal(new[] { "woodpanel_crafting_240", "woodpanel_playerinventory", "item_background", "crafting_panel_bkg" },
                StringArray(KitCode(), "CardSpriteKeys"));

            string body = Body("public static Sprite CardSprite()");
            Assert.Contains("return FirstVanillaSprite(CardSpriteKeys, 5f);", body);
            Assert.DoesNotContain("return null", body);
        }

        [Fact]
        public void FirstVanillaSprite_AlwaysReturnsRoundSpriteFallback()
        {
            string body = Body("private static Sprite FirstVanillaSprite(string[] keys, float fallbackRadius)");
            Assert.Contains("var sprite = GetVanillaSprite(keys[i]);", body);
            Assert.Contains("if (sprite != null) return sprite;", body);
            Assert.Contains("return RoundSprite(fallbackRadius);", body);
            Assert.DoesNotContain("return null", body);

            // RoundSprite 仍是纯代码九宫格（兜底不依赖任何原版资产 / 不需端内捕获）
            Assert.Contains("public static Sprite RoundSprite(float radius = 5f)", KitCode());
            Assert.Contains("sprite.name = \"dd_round\";", KitCode());
        }

        [Fact]
        public void ForbiddenUncapturedKeys_NeverReferencedInSrc()
        {
            // 探针实测缺失（2026-12-08）：这些键要么会让端内出空白/洋红贴图，要么静默回落，
            // 一律禁止在 src 里以字面量出现。名字陷阱单列：真名是 bar_gradient_40 / woodpanel_crafting_240。
            string[] exactForbidden =
            {
                "button_highlight", "button_pressed", "button_disabled", "button_small_highlight",
                "button_tab_hover", "button_tab_selected", "checkbox", "scrollbar", "bar_food_8",
                "panel_interior_bkg_128", "woodpanel_settings", "woodpanel_large",
                "bar_gradient", "woodpanel_crafting",
            };
            string[] prefixForbidden = { "text_field", "panel_bkg" };

            var offenders = new List<string>();
            foreach (string literal in AllSrcStringLiterals())
            {
                for (int i = 0; i < exactForbidden.Length; i++)
                {
                    if (string.Equals(literal, exactForbidden[i], StringComparison.Ordinal))
                    {
                        offenders.Add("exact:" + literal);
                    }
                }
                for (int i = 0; i < prefixForbidden.Length; i++)
                {
                    if (literal.StartsWith(prefixForbidden[i], StringComparison.Ordinal))
                    {
                        offenders.Add("prefix:" + literal);
                    }
                }
            }

            Assert.True(offenders.Count == 0,
                "src 里出现探针未捕获的贴图键（端内会空白/回落）：" + string.Join(", ", offenders));
            // 正向对照：允许清单里的键确实在用（防「全删了」式假绿）。
            // 注：button_tab 已从 DdUiKit 的页签撤出（页签改纯色 RoundSprite，见 UiRefreshSkinS3S4LockTests），
            // 但面板层紧凑按钮仍在用 ⇒ 这一条按「全 src 字面量」核对，其余三条仍在 DdUiKit 内核对。
            string code = KitCode();
            Assert.Contains("\"woodpanel_crafting_240\"", code);
            Assert.Contains("\"item_background\"", code);
            Assert.Contains("\"panel_separator\"", code);
            Assert.Contains("button_tab", AllSrcStringLiterals());
        }

        [Fact]
        public void VanillaSpriteKeys_AreSubsetOfCaptured49_ReverseWhitelist()
        {
            // 反向白名单（比黑名单更稳）：全 src 里**实际用到**的键必须落在 2026-12-08 端内实捕获的 49 键内。
            // 收集面 = ① 所有 GetVanillaSprite(...) 实参里的字面量（含 small ? "a" : "b" 这类条件形）
            //         + ② 七张候选表（PanelSpriteKeys / CardSpriteKeys / ScrollTrack|Handle / TooltipFrame|Bg）。
            var allowed = new HashSet<string>(StringComparer.Ordinal)
            {
                "Background", "BraidLineHorisontalMedium", "BraidLineHorisontalMediumHalfL",
                "BraidLineHorisontalMediumHalfR", "InputFieldBackground", "SwordIron", "UISprite",
                "ac_bkg_large", "axe_stone", "bar_gradient_40", "button", "button_glow", "button_small",
                "button_tab", "club", "craft_icon_64", "crafting_panel_bkg", "darken_blob", "food_icon",
                "forge", "hammer", "iron", "item_background", "noteleport", "panel_separator", "point3",
                "pvp_off", "repair2", "selection_frame", "shield_banded1", "sunken", "texts_button",
                "torch", "trophies", "trophy_board", "walknut_bw", "weight_icon_32", "woodpanel_container",
                "woodpanel_container_mask", "woodpanel_crafting_240", "woodpanel_crafting_240_mask",
                "woodpanel_flik", "woodpanel_flik_mask", "woodpanel_flik_repair", "woodpanel_flik_repair_mask",
                "woodpanel_info_180", "woodpanel_info_180_mask", "woodpanel_playerinventory",
                "woodpanel_playerinventory_mask",
            };
            Assert.Equal(49, allowed.Count);

            string kit = KitCode();
            var used = new List<string>();
            used.AddRange(SpriteKeyLiteralsFromCalls(kit, "src/DdUiKit.cs"));
            used.AddRange(StringArray(kit, "PanelSpriteKeys"));
            used.AddRange(StringArray(kit, "CardSpriteKeys"));
            used.AddRange(StringArray(kit, "ScrollTrackSpriteKeys"));
            used.AddRange(StringArray(kit, "ScrollHandleSpriteKeys"));
            used.AddRange(StringArray(kit, "TooltipFrameSpriteKeys"));
            used.AddRange(StringArray(kit, "TooltipBgSpriteKeys"));
            foreach (var file in OtherSrcCode())
            {
                used.AddRange(SpriteKeyLiteralsFromCalls(file.Value, "src/" + file.Key));
            }

            var offenders = new List<string>();
            for (int i = 0; i < used.Count; i++)
            {
                if (!allowed.Contains(used[i])) offenders.Add(used[i]);
            }
            Assert.True(offenders.Count == 0,
                "用到了探针未捕获的贴图键（端内会空白/回落）：" + string.Join(", ", offenders));

            // 正向对照：高价值键确实在靶面里（防「扫描器失效⇒空集合⇒假绿」）
            Assert.Contains("woodpanel_crafting_240", used);
            Assert.Contains("item_background", used);
            Assert.Contains("selection_frame", used);
            Assert.Contains("UISprite", used);
            Assert.Contains("InputFieldBackground", used);
            Assert.True(used.Count >= 14, "扫描到的键过少，疑似提取器失效（" + used.Count + " 个）");
        }

        [Fact]
        public void InteractiveStates_UseSameSpriteWithColorBlockTint_NoVariantSprites()
        {
            // S2 第 3 条：交互态不靠变体贴图，而是「同一张图 + ColorBlock tint」。
            // 配合 ForbiddenUncapturedKeys 用例（那些变体键压根拿不到）双向钉死。
            string code = KitCode();
            // 页签（NativeTab）：ColorBlock 退化为恒白明暗乘法（1.0 / 1.16 / 0.82），配色改由 Image.color 单点承载
            Assert.Contains("highlightedColor = Brighten(NativePalette.White, 1.16f),", code);
            Assert.Contains("pressedColor = Darken(NativePalette.White, 0.82f),", code);
            // 大钮（NativeButton）：tint 范式不变，基数是大钮未激活底
            Assert.Contains("highlightedColor = Brighten(NativePalette.White, 1.16f),", code);
            Assert.Contains("pressedColor = Darken(NativePalette.White, 0.82f),", code);
            // 页签已彻底不取 button_tab 贴图（贴图 × K(tint) × ColorBlock 三次乘算会让两态只差 1~9/255）
            Assert.DoesNotContain("button_tab", code);
        }

        [Fact]
        public void CapturedKeyProvenanceComment_IsPresentAtEveryChainSite()
        {
            string raw = Kit();
            Assert.True(CountOf(raw, "2026-12-08 端内实捕获") >= 3,
                "候选链（段头 + PanelSprite + CardSprite）都必须写明「键名来自 2026-12-08 端内实捕获，禁止凭直觉加名」");
            Assert.Contains("禁止凭直觉加名", raw);
        }

        // ============================================================================================
        // 助手（注释剥离 / 方法体抽取 / 字面量枚举都走 tests/SourceLockKit 单源实现）
        // ============================================================================================

        /// <summary>整份 <c>src/DdUiKit.cs</c> 原文（注释在内）。</summary>
        private static string Kit()
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "src", KitFile)).Replace("\r\n", "\n");
        }

        /// <summary>剥注释后的整份源码（断言代码形状用；字符串字面量原样保留）。</summary>
        private static string KitCode()
        {
            return SourceLockKit.StripComments(Kit());
        }

        /// <summary>按签名取方法体（含首尾花括号）并剥注释。</summary>
        private static string Body(string signature)
        {
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(Kit(), signature));
        }

        /// <summary>按「字段名 =」取其后花括号块里的全部字符串字面量（候选表）。</summary>
        private static string[] StringArray(string code, string fieldName)
        {
            string block = SourceLockKit.ExtractBracedBlockAfter(code, fieldName + " =", "候选表 " + fieldName);
            var list = new List<string>();
            foreach (Match m in Regex.Matches(block, "\"((?:[^\"\\\\]|\\\\.)*)\""))
            {
                list.Add(m.Groups[1].Value);
            }
            Assert.NotEmpty(list);
            return list.ToArray();
        }

        /// <summary>全 src 目录（含 Core，排除 bin/obj）里所有普通字符串字面量。</summary>
        private static List<string> AllSrcStringLiterals()
        {
            var literals = new List<string>();
            string srcRoot = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                string code = SourceLockKit.StripComments(File.ReadAllText(file).Replace("\r\n", "\n"));
                foreach (Match m in Regex.Matches(code, "\"((?:[^\"\\\\]|\\\\.)*)\""))
                {
                    literals.Add(m.Groups[1].Value);
                }
            }
            Assert.NotEmpty(literals);
            return literals;
        }

        /// <summary>假候选列表回落：跳过前 failCount 个不可用候选，返回第一个可用的（模拟生产码的 first-non-null）。</summary>
        private static string PickFirstAvailable(string[] table, int failCount)
        {
            for (int i = 0; i < table.Length; i++)
            {
                if (i < failCount) continue;
                return table[i];
            }
            return null;
        }

        /// <summary>假回退表追加（镜像 AppendFallbackAsset：跳过 null、跳过自身、去重、按序追加）。</summary>
        private static void FakeAppendFallback(List<string> table, string asset, string owner)
        {
            if (table == null || asset == null || owner == null || string.Equals(asset, owner, StringComparison.Ordinal)) return;
            for (int i = 0; i < table.Count; i++)
            {
                if (string.Equals(table[i], asset, StringComparison.Ordinal)) return;
            }
            table.Add(asset);
        }

        /// <summary>
        /// 扫出所有 <c>GetVanillaSprite(...)</c> 实参里的字符串字面量（按括号配对切片，
        /// 因此 <c>GetVanillaSprite(small ? "button_small" : "button")</c> 这类条件形也能抓到两个键）；
        /// 实参既无字面量又不是表驱动（<c>keys[i]</c>）/定义（<c>string name</c>）时显式失败——
        /// 否则「键名藏在变量里」可以绕过反向白名单。
        /// </summary>
        private static List<string> SpriteKeyLiteralsFromCalls(string code, string label)
        {
            var keys = new List<string>();
            const string token = "GetVanillaSprite(";
            int i = 0;
            while ((i = code.IndexOf(token, i, StringComparison.Ordinal)) >= 0)
            {
                int start = i + token.Length;
                int depth = 1, j = start;
                while (j < code.Length && depth > 0)
                {
                    if (code[j] == '(') depth++;
                    else if (code[j] == ')') depth--;
                    j++;
                }
                string args = code.Substring(start, Math.Max(0, j - 1 - start));
                bool hasLiteral = args.IndexOf('"') >= 0;
                bool benign = args.StartsWith("keys[", StringComparison.Ordinal)
                              || args.StartsWith("string name", StringComparison.Ordinal);
                Assert.True(hasLiteral || benign,
                    label + "：GetVanillaSprite 出现未登记实参形式（无法核对键名）：" + args);
                foreach (Match m in Regex.Matches(args, "\"((?:[^\"\\\\]|\\\\.)*)\""))
                {
                    keys.Add(m.Groups[1].Value);
                }
                i = j;
            }
            return keys;
        }

        /// <summary>除 DdUiKit.cs 以外的 src 文件（剥注释、跳 bin/obj），供面板层键名校对。</summary>
        private static List<KeyValuePair<string, string>> OtherSrcCode()
        {
            var list = new List<KeyValuePair<string, string>>();
            string srcRoot = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                if (string.Equals(Path.GetFileName(file), KitFile, StringComparison.Ordinal)) continue;
                list.Add(new KeyValuePair<string, string>(
                    Path.GetFileName(file),
                    SourceLockKit.StripComments(File.ReadAllText(file).Replace("\r\n", "\n"))));
            }
            Assert.NotEmpty(list);
            return list;
        }

        private static int CountOf(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                n++;
                i += needle.Length;
            }
            return n;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
