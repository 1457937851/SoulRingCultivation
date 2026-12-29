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
    /// 伤害范围可视化波次 G6c xUnit：**武魂剪影的器武魂分支**从「自拼几何」换成「原版武器模型克隆」。
    ///
    /// 规格书口径（E:/tools/dd-backlog/range-vfx-wave-spec.md §5-G6 与 §2.8.1）：
    ///   ① **换皮存在性**：器武魂分支正常路径消费现成入口 `SkillProjectiles.CreateSwordVisual`（零新管线）
    ///      + 78 条武器白名单按武魂族映射（`SkillVanillaWeaponCatalog`）。
    ///   ② **材质契约铁律**：三个调用方（DdPhantomVfx/DdOrbitAuraVfx/DdCauldronVfx）传入共享 glow 材质并在
    ///      自己 OnDestroy 统一 Destroy ⇒ 构建器必须把**传入的材质直赋**给克隆渲染器；剪影路径
    ///      **禁 new Material / CloneTintedMaterial**（否则那一次 Destroy 覆盖不到 ⇒ 泄漏）。
    ///   ③ **分支边界**：兽/Boss/鼎/护甲/盾分支源码原样保留（G6d 另片，不静默半改）。
    ///   ④ **取件失败**：告警一次 + 旧程序化轮廓紧急回落（禁令唯一豁免边）。
    ///
    /// **诚实声明（存在性锁天花板）**：测试工程只引 Core（tests/DouluoDalu.Tests.csproj 无 UnityEngine 引用），
    /// 所以本类锁的是**纯核心映射表**与**源码结构/顺序**，不是运行时行为——真的克隆出了几件网格、材质是不是
    /// 同一份实例、剪影观感与尺寸，由端内回归 + 尘目检签字兜底（交付义务里逐条登记）。
    /// </summary>
    public sealed class WuhunPhantomReskinTests
    {
        // ============================================================================================
        // 1. 武魂族 → 武器 prefab 映射（纯核心，零 Unity，可直接跑）
        // ============================================================================================

        /// <summary>白名单覆盖的 12 个器武魂族（= 剪影走克隆的族）；其余武魂一律保留自拼分支。</summary>
        private static readonly string[] s_weaponFamilies =
        {
            "W01", "W02", "W03", "W04", "W05", "W06", "W07", "W08", "W10", "W19", "W20", "W21"
        };

        [Fact]
        public void PhantomWeaponMap_MirrorsTierTableHead_ForAllWeaponFamilies()
        {
            // 常驻影子：映射必须与「档位表首项」逐族相等（后者是白名单的唯一真源，见 BuildEntries）。
            // 每族都断言 ⇒ 只要有一族漂移就红，不会因为「大部分族没变」而假绿。
            Assert.Equal(12, s_weaponFamilies.Length);
            for (int i = 0; i < s_weaponFamilies.Length; i++)
            {
                string family = s_weaponFamilies[i];
                string expected = SoulWeaponTiers.WeaponFor(family)[0];   // 该族最低档武器

                string prefab;
                Assert.True(SkillVanillaWeaponCatalog.TryPhantomWeaponFor(family, out prefab),
                    family + " 是器武魂族，剪影必须走原版武器克隆");

                Assert.Equal(expected, prefab);                                       // 影子：与档位表首项同源
                Assert.True(SkillVanillaWeaponCatalog.IsWhitelisted(prefab),          // 值域：必须落在 78 条白名单内
                    family + " 映射出的 prefab 不在白名单内：" + prefab);
                Assert.Equal(family, SkillVanillaWeaponCatalog.SoulIdOf(prefab));     // 归属：族别不能串
            }

            // 白名单条目数不变（78 条四链闭环的另一半在 SkillWeaponPrefabTests，本片零改动）
            Assert.Equal(78, SkillVanillaWeaponCatalog.Count);
        }

        [Fact]
        public void PhantomWeaponMap_PinnedLiteralTable_ForcesDeliberateEdits()
        {
            // 钉死字面量（与上一例的「影子」双保险）：档位表若被重排/换档，本例必须**有人来改**
            // ——否则剪影会静默换成另一把武器（这类漂移在运行时只表现为「观感变了」，没有报错）。
            var expected = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "W01", "SwordWood" },        // 剑
                { "W02", "AxeStone" },         // 斧
                { "W03", "MaceWood" },         // 锤
                { "W04", "SpearFlint" },       // 矛
                { "W05", "AtgeirWood" },       // 长戟
                { "W06", "KnifeWood" },        // 匕首
                { "W07", "Bow" },              // 弓
                { "W08", "CrossbowArbalest" }, // 弩
                { "W10", "StaffFireball" },    // 法杖
                { "W19", "THSwordWood" },      // 双手剑
                { "W20", "BattleaxeWood" },    // 战斧
                { "W21", "SledgeWood" }        // 巨锤
            };

            Assert.Equal(s_weaponFamilies.Length, expected.Count);
            foreach (var pair in expected)
            {
                string prefab;
                Assert.True(SkillVanillaWeaponCatalog.TryPhantomWeaponFor(pair.Key, out prefab), pair.Key);
                Assert.Equal(pair.Value, prefab);
            }
        }

        [Fact]
        public void PhantomWeaponMap_DivergesBetweenFamilies()
        {
            // **强制分歧断言**：影子锁最容易假绿的方式是「所有族都返回同一个东西」（比如都返回默认剑）。
            // 所以这里不但要求 12 族两两不同，还点名几组「形状差异最大」的族必须不同。
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < s_weaponFamilies.Length; i++)
            {
                string prefab;
                Assert.True(SkillVanillaWeaponCatalog.TryPhantomWeaponFor(s_weaponFamilies[i], out prefab));
                Assert.True(seen.Add(prefab), "两个武魂族映射到同一把武器（剪影会看不出族别）：" + prefab);
            }
            Assert.Equal(12, seen.Count);

            // 点名分歧（改坏必红）：斧≠锤、矛≠战斧、弓≠弩、锤≠巨锤、匕首≠双手剑
            Assert.NotEqual(PrefabOf("W02"), PrefabOf("W03"));
            Assert.NotEqual(PrefabOf("W04"), PrefabOf("W20"));
            Assert.NotEqual(PrefabOf("W07"), PrefabOf("W08"));
            Assert.NotEqual(PrefabOf("W03"), PrefabOf("W21"));
            Assert.NotEqual(PrefabOf("W06"), PrefabOf("W19"));
        }

        [Fact]
        public void PhantomWeaponMap_ExcludesSoulsWithoutWeaponCounterpart()
        {
            // 没有「武器」对应物的武魂族 ⇒ false（继续走自拼分支，G6d 另片）：
            // 护甲 W11-W13 / 工具 W15-W17 / 盾 W18 / 灵肴鼎 W22（白名单建表时按同一口径排除，见文件头）。
            string[] excluded = { "W11", "W12", "W13", "W15", "W16", "W17", "W18", "W22" };
            for (int i = 0; i < excluded.Length; i++)
            {
                string prefab = "sentinel";
                Assert.False(SkillVanillaWeaponCatalog.TryPhantomWeaponFor(excluded[i], out prefab),
                    excluded[i] + " 没有武器对应物，剪影必须保留自拼分支");
                Assert.Equal("", prefab);   // 失败时不得留下半个值（调用方按「未命中 ⇒ 自拼」分流）
            }

            // 兽/Boss 武魂同理（B*/S* 走 G6d，一个都不能被武器克隆吃掉）
            string[] beasts = { "B01", "B05", "B28", "S01", "S02", "S04", "S06", "S07", "S08" };
            for (int i = 0; i < beasts.Length; i++)
            {
                string prefab;
                Assert.False(SkillVanillaWeaponCatalog.TryPhantomWeaponFor(beasts[i], out prefab), beasts[i]);
            }
        }

        [Fact]
        public void PhantomWeaponMap_UnknownIdFallsBackToTheDefaultSword()
        {
            // 空/非 W 开头的未知 id = 历史 else 分支（默认剑）⇒ true + LastResortPrefab（剪影仍是克隆件，不是自拼）
            // 注：以 B/S 开头的 id 归兽/Boss（见下一例），不得当「未知」处理
            string[] generic = { "", "   ", "generic", "X99", "DD_PHANTOM" };
            for (int i = 0; i < generic.Length; i++)
            {
                string prefab;
                Assert.True(SkillVanillaWeaponCatalog.TryPhantomWeaponFor(generic[i], out prefab), "输入：" + generic[i]);
                Assert.Equal(SkillVanillaWeaponCatalog.LastResortPrefab, prefab);
                Assert.True(SkillVanillaWeaponCatalog.IsWhitelisted(prefab));
            }

            // W 族但白名单未覆盖（不存在的族号）⇒ false（保留自拼，不猜武器）
            string[] unlistedW = { "W14", "W99" };
            for (int i = 0; i < unlistedW.Length; i++)
            {
                string prefab;
                Assert.False(SkillVanillaWeaponCatalog.TryPhantomWeaponFor(unlistedW[i], out prefab), unlistedW[i]);
            }
        }

        [Fact]
        public void PhantomWeaponMap_IsCaseAndSpaceInsensitive()
        {
            // 构建器自己会 Trim+Upper，但纯核心层也须宽容（工坊/控制台可能塞小写）
            Assert.Equal(PrefabOf("W02"), PrefabOf(" w02 "));
            Assert.Equal(PrefabOf("W02"), PrefabOf("w02"));
            Assert.Equal(PrefabOf("W21"), PrefabOf("\tW21 "));

            string prefab;
            Assert.False(SkillVanillaWeaponCatalog.TryPhantomWeaponFor(" b05 ", out prefab));
            Assert.False(SkillVanillaWeaponCatalog.TryPhantomWeaponFor("w22", out prefab));
        }

        // ============================================================================================
        // 2. 构建器源码结构（换皮存在性 / 材质契约 / 分支边界 / 告警闸）
        // ============================================================================================

        [Fact]
        public void PhantomBuilder_WeaponFamiliesConsumeTheVanillaCloneEntry()
        {
            string dispatch = PhantomBodyNoComments("public static GameObject CreateWuhunPhantomVisual(string wuhunId, Material mat, float scale)");
            string clone = PhantomBodyNoComments("private static bool TryBuildVanillaWeaponPhantom(GameObject root, string wid, string weaponPrefab, Material mat)");

            // 入口分流：族→prefab 走白名单映射（禁第二份名字表），命中后进克隆分支
            Assert.Contains("SkillVanillaWeaponCatalog.TryPhantomWeaponFor(wid, out weaponPrefab)", dispatch);
            Assert.Contains("TryBuildVanillaWeaponPhantom(root, wid, weaponPrefab, mat)", dispatch);

            // 现成入口零新管线：四参重载（parent/color/scale/prefab），prefab 按族钉死
            Assert.Contains("SkillProjectiles.CreateSwordVisual(root.transform, Color.white, PhantomWeaponScale, weaponPrefab)", clone);
            // 尺寸对齐常量存在，且落在 weaponScale 钳制区间内（SkillProjectileExtras：0.5–3；越界会被静默钳回，
            // 剪影尺寸就不再是「按旧轮廓高对齐」那个值）
            string file = PhantomFile();
            Assert.Contains("private const float PhantomWeaponScale = 2.0f;", file);
            const float phantomWeaponScale = 2.0f;
            Assert.InRange(phantomWeaponScale, SkillProjectileExtras.MinWeaponScale, SkillProjectileExtras.MaxWeaponScale);
        }

        [Fact]
        public void PhantomBuilder_AssignsCallerMaterial_AndReclaimsCloneInstances()
        {
            string clone = PhantomBodyNoComments("private static bool TryBuildVanillaWeaponPhantom(GameObject root, string wid, string weaponPrefab, Material mat)");

            // 材质契约：调用方那份共享材质直赋给每个克隆渲染器（剪影 = 发光轮廓）
            Assert.Contains("r.sharedMaterial = mat;", clone);
            // 克隆件自带的临时材质实例必须当场回收（否则调用方 Destroy(_mat) 覆盖不到 ⇒ 泄漏）
            Assert.Contains("SkillProjectiles.DestroyClonedMaterials(weapon)", clone);

            // 负向锁：剪影路径不许自己造材质（new Material / CloneTintedMaterial / ProcAssets.GetMaterial 三条口子全封）
            string code = PhantomBodyCode("public static GameObject CreateWuhunPhantomVisual(string wuhunId, Material mat, float scale)");
            string cloneCode = PhantomBodyCode("private static bool TryBuildVanillaWeaponPhantom(GameObject root, string wid, string weaponPrefab, Material mat)");
            string[] forbidden = { "new Material(", "CloneTintedMaterial(", "GetMaterial(" };
            for (int i = 0; i < forbidden.Length; i++)
            {
                Assert.DoesNotContain(forbidden[i], code);
                Assert.DoesNotContain(forbidden[i], cloneCode);
            }
        }

        [Fact]
        public void PhantomBuilder_NormalPathBuildsNoPrimitives()
        {
            // 禁令区：3D 实体禁代码自拼几何。正常路径（分流 + 克隆接入）里连 CreatePrimitive 都不许出现；
            // 自拼只剩「紧急回落 / 兽 Boss 鼎原样保留」那一个方法（规格书 §5-G6「紧急回落除外的分支级锚定」）。
            Assert.DoesNotContain("CreatePrimitive",
                PhantomBodyCode("public static GameObject CreateWuhunPhantomVisual(string wuhunId, Material mat, float scale)"));
            Assert.DoesNotContain("CreatePrimitive",
                PhantomBodyCode("private static bool TryBuildVanillaWeaponPhantom(GameObject root, string wid, string weaponPrefab, Material mat)"));

            // 紧急回落/原样保留的那一侧仍在，且仍用原来的拼装件（豁免边显式存在，不静默删视觉）
            string procedural = PhantomBodyNoComments("private static void BuildProceduralPhantom(GameObject root, string wid, Material mat)");
            Assert.Contains("AddPrimitivePart(", procedural);
        }

        [Fact]
        public void PhantomBuilder_KeepsBeastBossCauldronArmorBranchesVerbatim()
        {
            // 分支边界锁：兽/Boss/鼎/护甲/盾分支在 G6d 未就绪前**原样保留**（不静默半改）。
            // 逐条钉死分支头（含字符串字面量 ⇒ 用剔注释版，字符串保留）。
            string procedural = PhantomBodyNoComments("private static void BuildProceduralPhantom(GameObject root, string wid, Material mat)");

            Assert.Contains("wid == \"W11\" || wid == \"W12\" || wid == \"W13\" || wid == \"W18\"", procedural);  // 护甲 + 盾
            Assert.Contains("wid == \"W22\"", procedural);                                                        // 灵肴鼎（food 预设硬编码）
            Assert.Contains("wid == \"B05\" || wid == \"S04\" || wid == \"S07\"", procedural);                    // 龙类
            Assert.Contains("wid == \"S06\"", procedural);                                                        // 虫群女王
            Assert.Contains("wid == \"S02\"", procedural);                                                        // 古树图腾
            Assert.Contains("wid.StartsWith(\"B\", StringComparison.Ordinal) || wid.StartsWith(\"S\", StringComparison.Ordinal)",
                procedural);                                                                                      // 通用兽/Boss 轮廓
        }

        [Fact]
        public void PhantomBuilder_WarnsOnceThenFallsBackToProcedural()
        {
            // 告警闸：先判日志通道再占去重槽（S4 教训：先 Add 会把槽白吃一次）
            string slot = PhantomBodyNoComments("private static bool TakePhantomFallbackWarnSlot(string wid, string weaponPrefab)");
            int slotNullCheck = slot.IndexOf("if (DouluoPlugin.Log == null) return false;", StringComparison.Ordinal);
            int slotAdd = slot.IndexOf("s_warnedPhantomFallback.Add(", StringComparison.Ordinal);
            Assert.True(slotNullCheck >= 0, "日志通道判空缺失");
            Assert.True(slotAdd > slotNullCheck, "去重槽必须在日志可用之后才写");

            // 告警口：去重槽 + 真打日志（文案单源）
            string warn = PhantomBodyNoComments("private static void WarnPhantomFallbackOnce(string wid, string weaponPrefab, string reason)");
            Assert.Contains("TakePhantomFallbackWarnSlot(wid, weaponPrefab)", warn);
            Assert.Contains("LogWarning(", warn);
            Assert.Contains("PhantomFallbackMessage(wid, weaponPrefab", warn);

            // 三条失败口（ZNetScene 未登记 / 无网格 / 构建器返回 null）全部经告警闸 + 子树丢弃
            string clone = PhantomBodyNoComments("private static bool TryBuildVanillaWeaponPhantom(GameObject root, string wid, string weaponPrefab, Material mat)");
            Assert.True(CountOccurrences(clone, "WarnPhantomFallbackOnce(") >= 3, "失败路径必须逐条告警");
            Assert.Contains("DiscardWeaponClone(weapon)", clone);

            // 异常口不许静默吞：catch 块内必须有**直接**日志调用（Gate b「silent catch」棘轮的同一判据），
            // 并且与正常失败口共用同一张去重槽（否则一刷屏就不可读）
            string catchBlock = SourceLockKit.ExtractBracedBlockAfter(clone, "catch (Exception e)", "catch 块");
            Assert.Contains("DouluoPlugin.Log.LogWarning(", catchBlock);
            Assert.Contains("TakePhantomFallbackWarnSlot(", catchBlock);
            Assert.Contains("DiscardWeaponClone(weapon)", catchBlock);

            // 回落顺序锁：先试克隆，失败才走程序化（顺序反了 = 永远看不到克隆件）
            string dispatch = PhantomBodyNoComments("public static GameObject CreateWuhunPhantomVisual(string wuhunId, Material mat, float scale)");
            int tryClone = dispatch.IndexOf("TryBuildVanillaWeaponPhantom(", StringComparison.Ordinal);
            int fallback = dispatch.IndexOf("BuildProceduralPhantom(root, wid, mat)", StringComparison.Ordinal);
            Assert.True(tryClone >= 0 && fallback > tryClone, "程序化回落必须在克隆失败之后（且仍在 if(!TryBuild…) 里）");
        }

        [Fact]
        public void PhantomBuilder_AppliesScaleExactlyOnceAtTheRoot()
        {
            // 尺寸口径：世界尺寸只由调用方的 0.65/0.36/0.68 × scale 在**根节点**应用一次；
            // 克隆件自己的 weaponScale（PhantomWeaponScale）只负责「模型长度 → 旧轮廓局部高度」那一层。
            // 两处相乘是设计，但根节点这一句必须恰一份（平方倍率是这仓踩过的老坑，refine#2 P0）。
            string file = PhantomFile();
            Assert.Equal(1, CountOccurrences(file, "root.transform.localScale = Vector3.one * Mathf.Max(0.2f, scale);"));
        }

        [Fact]
        public void PhantomCallers_KeepSignatureAndScaleWiring()
        {
            // 三个调用方零改动（diff 面的**存在性**证据：调用点/实参/数量都没变；
            // 真 diff 面由 git 审查看，这里只防「顺手改了调用方」这种静默漂移）。
            string fx = ReadSource("src", "SoulSkillFx.cs");
            Assert.Equal(3, CountOccurrences(fx, "ProcAssets.CreateWuhunPhantomVisual("));
            Assert.Contains("ProcAssets.CreateWuhunPhantomVisual(wuhunId, mat, 0.65f * scale)", fx);      // DdPhantomVfx
            Assert.Contains("ProcAssets.CreateWuhunPhantomVisual(wuhunId, mat, 0.36f * scale)", fx);      // DdOrbitAuraVfx
            Assert.Contains("ProcAssets.CreateWuhunPhantomVisual(\"W22\", mat, 0.68f * scale)", fx);      // DdCauldronVfx
            // 构建器签名本身零变更（三个调用方都靠这个签名 + 共享 mat 契约）
            Assert.Contains("public static GameObject CreateWuhunPhantomVisual(string wuhunId, Material mat, float scale)",
                PhantomFile());
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static string PrefabOf(string soulId)
        {
            string prefab;
            Assert.True(SkillVanillaWeaponCatalog.TryPhantomWeaponFor(soulId, out prefab), soulId);
            return prefab;
        }

        private static string PhantomFile()
        {
            return ReadSource("src", "ProcAssets.cs");
        }

        /// <summary>方法体原文（含注释，字符串保留）——用于含字面量的存在性/分支头断言。</summary>
        private static string PhantomBodyNoComments(string signature)
        {
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(PhantomFile(), signature));
        }

        /// <summary>方法体「代码面」（注释与字符串内容都剔掉）——用于负向锁（防注释里的词把锁搅黄）。</summary>
        private static string PhantomBodyCode(string signature)
        {
            return SourceLockKit.ExtractMethodBodyCode(PhantomFile(), signature);
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                at += needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
