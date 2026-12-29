using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 武魂祭坛「蓝化守护石＋六环」建模规则锁（2026-12-24 尘拍板：祭坛中心改成 Valheim 原版守护石蓝化克隆，
    /// 六环水平同轴套在守护石外、全部环不高于守护石；cfg 魂环显示风格切换时祭坛环 ≤0.5s 热切）。
    /// 规格真源：.scratch/mp-altar-rings/guardstone-altar-preview.png + guardstone-altar-preview-notes.md。
    /// 锁六件事：
    ///   ① 六档几何表（年份/半径/高度）逐项等于规格，半径与高度自下而上递增、最上为百万年；
    ///   ② 硬约束「全部环不高于守护石」（最高环心 1.46 + 半带宽 0.03 = 1.49 &lt; 石高 1.613；含浮沉峰顶 1.505 仍 &lt; 1.613）；
    ///   ③ 守护石蓝化/点光/碰撞常量与源码锁（克隆材质 + 去色贴图×蓝 + 不可读回落 _Color；无 Ward/无 Instantiate；
    ///      交互碰撞＝照抄原版 guard_stone 节点上的 MeshCollider：sharedMesh=原版守护石网格、凸包(convex=true)、非 trigger；
    ///      AwakenAltar 的 BoxCollider 降级为「取不到守护石时的兜底盒」，DescribeState 改找子物体 Collider）；
    ///   ④ 六档配色全部走全局真源（无祭坛专用色）＋ 旧中心水晶整体删除的负锁；
    ///   ⑤ 源码锁：AwakenAltar.cs 使用 AltarGuardstoneVisual.TryBuild / SoulRingVisual.Create / DdAltarRingTower / DdAwakenAltar；
    ///   ⑥ cfg 显示风格热切复用 SoulRingVisual.RefreshFaceStyleOnModel 单源（不复制贴图选择实现）；
    ///   ⑦ 2026-12-25 尘拍板：六环每档独立转速幅值（36/30/24/18/12/6 度/秒，越往上越慢、两两不等、均 >0）＋选项 C 相邻环转向正负交替（+ − + − + −），浮沉不变。
    /// </summary>
    public sealed class AltarRingTowerRulesTests
    {
        [Fact]
        public void Unit_SixTierTable_MatchesSpec()
        {
            Assert.Equal(6, AltarRingTowerRules.TierCount);
            int[] years = { 10, 100, 1000, 10000, 100000, 1000000 };
            float[] radii = { 0.58f, 0.64f, 0.70f, 0.77f, 0.84f, 0.92f };
            float[] heights = { 0.16f, 0.42f, 0.68f, 0.94f, 1.20f, 1.46f };

            Assert.Equal(years.Length, AltarRingTowerRules.TierYears.Length);
            Assert.Equal(radii.Length, AltarRingTowerRules.RingRadii.Length);
            Assert.Equal(heights.Length, AltarRingTowerRules.RingHeights.Length);

            for (int i = 0; i < years.Length; i++)
            {
                Assert.Equal(years[i], AltarRingTowerRules.YearAt(i));
                Assert.Equal(radii[i], AltarRingTowerRules.RadiusAt(i));
                Assert.Equal(heights[i], AltarRingTowerRules.HeightAt(i));
            }

            // 档距 0.26m，自下而上严格递增，最上为百万年（最大）
            for (int i = 1; i < years.Length; i++)
            {
                Assert.True(AltarRingTowerRules.RingRadii[i] > AltarRingTowerRules.RingRadii[i - 1], "半径必须自下而上递增");
                Assert.True(AltarRingTowerRules.RingHeights[i] > AltarRingTowerRules.RingHeights[i - 1], "高度必须自下而上递增");
                Assert.Equal(0.26f, AltarRingTowerRules.RingHeights[i] - AltarRingTowerRules.RingHeights[i - 1], 3);
            }
            Assert.Equal(1000000, AltarRingTowerRules.YearAt(AltarRingTowerRules.TierCount - 1));
            Assert.Equal(0.92f, AltarRingTowerRules.RadiusAt(AltarRingTowerRules.TierCount - 1));
            Assert.Equal(1.46f, AltarRingTowerRules.HeightAt(AltarRingTowerRules.TierCount - 1));
        }

        [Fact]
        public void Unit_RingsNeverExceedGuardstoneHeight()
        {
            // 守护石世界尺寸（origin 在底部 y=0）：宽 1.031 × 高 1.613 × 深 0.785 m
            Assert.Equal(1.031f, AltarRingTowerRules.GuardstoneWidth, 4);
            Assert.Equal(1.613f, AltarRingTowerRules.GuardstoneHeight, 4);
            Assert.Equal(0.785f, AltarRingTowerRules.GuardstoneDepth, 4);
            Assert.Equal(0.03f, AltarRingTowerRules.RingBandHalfHeight, 4);

            // 每一档：环顶（环心 + 半带宽）严格低于守护石高；含浮沉峰顶（+BobAmplitude）也不超过守护石
            for (int i = 0; i < AltarRingTowerRules.TierCount; i++)
            {
                float top = AltarRingTowerRules.HeightAt(i) + AltarRingTowerRules.RingBandHalfHeight;
                float peak = top + AltarRingTowerRules.BobAmplitude;
                Assert.True(top < AltarRingTowerRules.GuardstoneHeight, "第 " + i + " 档环顶不得高于守护石");
                Assert.True(peak < AltarRingTowerRules.GuardstoneHeight, "第 " + i + " 档浮沉峰顶不得高于守护石");
            }

            // 最高环（百万年）：环心 1.46 + 半高 0.03 = 1.49；石高 1.613 → 余量 ≈0.123m
            float maxTop = AltarRingTowerRules.HeightAt(AltarRingTowerRules.TierCount - 1) + AltarRingTowerRules.RingBandHalfHeight;
            Assert.Equal(1.49f, maxTop, 3);
            Assert.True(AltarRingTowerRules.GuardstoneHeight - maxTop >= 0.12f, "环顶与石顶至少留 0.12m 余量");

            // 浮沉峰顶 1.46 + 0.015 + 0.03 = 1.505 < 1.613（禁止总高超过 1.61）
            float maxPeak = AltarRingTowerRules.HeightAt(AltarRingTowerRules.TierCount - 1)
                + AltarRingTowerRules.BobAmplitude + AltarRingTowerRules.RingBandHalfHeight;
            Assert.Equal(1.505f, maxPeak, 3);
            Assert.True(maxPeak < 1.61f, "浮沉峰顶总高不得超过 1.61m");
            Assert.True(maxPeak < AltarRingTowerRules.GuardstoneHeight, "浮沉峰顶不得超过守护石高 1.613m");
        }

        [Fact]
        public void Unit_SixTiers_AllUseGlobalSource_NoAltarCustomPalette()
        {
            // 2026-12-24 尘拍板：祭坛环塔不再有专用色，六档全部取 MonsterYear 真源。
            // 负锁：旧祭坛专用色常量/函数已删（防回潮）。
            string rules = StripComments(ReadSource("src", "Core", "AltarRingTowerRules.cs"));
            Assert.DoesNotContain("UsesAltarCustomColor", rules);
            Assert.DoesNotContain("MillionBody", rules);
            Assert.DoesNotContain("MillionGlow", rules);
            Assert.DoesNotContain("FFF5CC", rules);
            Assert.DoesNotContain("FFFBE8", rules);

            string altar = StripComments(ReadSource("src", "AwakenAltar.cs"));
            Assert.DoesNotContain("UsesAltarCustomColor", altar);
            Assert.Equal(1, CountOf(altar, "MonsterYear.RingBodyColor(year)"));
            Assert.Equal(1, CountOf(altar, "MonsterYear.RingGlowColor(year)"));

            // 真源百万年 = 古铜金 #A96F16（RGB 169,111,22，alpha 沿用 0.95）
            Assert.Equal("A96F16", MonsterYearColorRules.RingBodyHex(1000000));
            Assert.Equal("A96F16", MonsterYearColorRules.RingBodyHex(1500000));
            MonsterYearColorRules.RingBodyRgba(1500000, out float br, out float bg, out float bb, out float ba);
            Assert.Equal(0.663f, br, 4);
            Assert.Equal(0.435f, bg, 4);
            Assert.Equal(0.086f, bb, 4);
            Assert.Equal(0.95f, ba, 4);

            // 光晕亮线 = #FFD86B（RGB 255,216,107，alpha 沿用 0.66）：源码字面量 + 同 ColorUtility 舍入口径换算
            string my = StripComments(ReadSource("src", "MonsterYear.cs"));
            Assert.Contains("return new Color(1.00f, 0.847f, 0.420f, 0.66f);", my);
            Assert.Equal("FFD86B", ToHex(1.00f, 0.847f, 0.420f));
        }

        [Fact]
        public void Unit_AnimationParamsAndStyleRefresh_MatchSpec()
        {
            // 2026-12-25 尘拍板：每档独立转速幅值表（度/秒），十年最快 → 百万年最慢，六档两两不等、全 > 0
            // 选项 C：转向按档位下标正负交替（偶数 +、奇数 −）⇒ 实际角速度符号形如 + − + − + −
            float[] speeds = { 36f, 30f, 24f, 18f, 12f, 6f };
            int[] directions = { 1, -1, 1, -1, 1, -1 };
            float[] signedSpeeds = { 36f, -30f, 24f, -18f, 12f, -6f };
            Assert.Equal(AltarRingTowerRules.TierCount, AltarRingTowerRules.RingSpinDegreesPerSecond.Length);
            for (int i = 0; i < speeds.Length; i++)
            {
                Assert.Equal(speeds[i], AltarRingTowerRules.RingSpinDegreesPerSecond[i]);
                Assert.Equal(speeds[i], AltarRingTowerRules.SpinDegreesPerSecondAt(i));
                Assert.True(AltarRingTowerRules.SpinDegreesPerSecondAt(i) > 0f, "第 " + i + " 档转速幅值必须 > 0");
                // 转向交替：SpinDirectionAt 形如 + − + − + −，且与 SpinAngleAt 的符号一致
                Assert.Equal(directions[i], AltarRingTowerRules.SpinDirectionAt(i));
                Assert.Equal((i % 2 == 0) ? 1 : -1, AltarRingTowerRules.SpinDirectionAt(i));
                if (i > 0) Assert.NotEqual(AltarRingTowerRules.SpinDirectionAt(i), AltarRingTowerRules.SpinDirectionAt(i - 1));
            }
            // 从十年到百万年严格递减（越往上越慢）
            for (int i = 1; i < speeds.Length; i++)
            {
                Assert.True(
                    AltarRingTowerRules.SpinDegreesPerSecondAt(i) < AltarRingTowerRules.SpinDegreesPerSecondAt(i - 1),
                    "第 " + i + " 档转速必须严格小于第 " + (i - 1) + " 档（越往上越慢）");
            }
            // 六档速度两两全不相等（各转各的、不同步）
            for (int i = 0; i < speeds.Length; i++)
            {
                for (int j = i + 1; j < speeds.Length; j++)
                {
                    Assert.NotEqual(
                        AltarRingTowerRules.SpinDegreesPerSecondAt(i),
                        AltarRingTowerRules.SpinDegreesPerSecondAt(j));
                }
            }
            // 每档自转角 = 各自带符号转速 × 累计时间（起点 0° 不跳变；正时刻符号形如 + − + − + −）
            for (int i = 0; i < speeds.Length; i++)
            {
                Assert.Equal(0f, AltarRingTowerRules.SpinAngleAt(i, 0f), 5);
                Assert.Equal(signedSpeeds[i], AltarRingTowerRules.SpinAngleAt(i, 1f), 5);
                Assert.Equal(Math.Sign(AltarRingTowerRules.SpinAngleAt(i, 1.5f)), directions[i]);
                Assert.Equal(speeds[i], Math.Abs(AltarRingTowerRules.SpinAngleAt(i, 1f)), 5);
            }
            // 正负符号逐档交替（+ − + − + −）：相邻两档角度符号相反
            for (int i = 1; i < speeds.Length; i++)
            {
                Assert.True(
                    AltarRingTowerRules.SpinAngleAt(i, 2f) * AltarRingTowerRules.SpinAngleAt(i - 1, 2f) < 0f,
                    "第 " + i + " 档与第 " + (i - 1) + " 档转向必须相反");
            }
            // 同一时间下越往上转过的角度绝对值越小（幅值严格递减、不同步）
            for (int i = 1; i < speeds.Length; i++)
            {
                Assert.True(
                    Math.Abs(AltarRingTowerRules.SpinAngleAt(i, 2f)) < Math.Abs(AltarRingTowerRules.SpinAngleAt(i - 1, 2f)),
                    "同一时间下第 " + i + " 档角度幅值必须小于第 " + (i - 1) + " 档");
            }

            // 浮沉保持不变：同相位、幅度 ±0.015m、周期 3s
            Assert.Equal(0.015f, AltarRingTowerRules.BobAmplitude);
            Assert.Equal(3f, AltarRingTowerRules.BobPeriodSeconds);
            // 同相位：周期 3s，t=0.75s 到峰值 +amp，t=2.25s 到谷值 -amp
            Assert.Equal(0f, AltarRingTowerRules.BobOffsetAt(0f), 5);
            Assert.Equal(AltarRingTowerRules.BobAmplitude, AltarRingTowerRules.BobOffsetAt(0.75f), 5);
            Assert.Equal(-AltarRingTowerRules.BobAmplitude, AltarRingTowerRules.BobOffsetAt(2.25f), 5);
            // cfg 显示风格热切巡检周期 0.5s（切换后 ≤0.5s 生效）
            Assert.Equal(0.5f, AltarRingTowerRules.StyleRefreshIntervalSeconds);
        }

        [Fact]
        public void SourceLock_RingTowerUpdate_PerRingSpinAngle_NoSharedRotation()
        {
            string altar = SourceLockKit.StripComments(ReadSource("src", "AwakenAltar.cs"));
            string towerBody = SliceMethodBody(altar, "void Update()");
            Assert.False(string.IsNullOrEmpty(towerBody));

            // 每环用自己的档位索引算自转角（循环体内逐环算，不得抽到循环外当公共 rot 导致实际同速）
            Assert.Contains("AltarRingTowerRules.SpinAngleAt(tier, elapsed)", towerBody);
            Assert.DoesNotContain("Quaternion rot = ", towerBody);
            Assert.DoesNotContain("SpinAngleAt(t)", towerBody);
            // 首帧基准：组件启动首帧 elapsed=0 ⇒ 回到 identity（不瞬移）
            Assert.Contains("if (_startTime < 0f) _startTime = t;", towerBody);
            Assert.Contains("float elapsed = t - _startTime;", towerBody);
            // 浮沉仍同相位共享（尘只说改转速）
            Assert.Contains("float yOffset = AltarRingTowerRules.BobOffsetAt(t);", towerBody);

            // 规则层源码锁：转向按 tier 奇偶交替（+1 / −1），SpinAngleAt 带方向乘入、未直接写死全正向
            string rules = SourceLockKit.StripComments(ReadSource("src", "Core", "AltarRingTowerRules.cs"));
            string dirBody = SliceMethodBody(rules, "int SpinDirectionAt(int tierIndex)");
            Assert.False(string.IsNullOrEmpty(dirBody));
            Assert.Contains("(tierIndex % 2 == 0) ? 1 : -1", dirBody);
            string angleBody = SliceMethodBody(rules, "float SpinAngleAt(int tierIndex, float elapsedSeconds)");
            Assert.False(string.IsNullOrEmpty(angleBody));
            Assert.Contains("SpinDirectionAt(tierIndex)", angleBody);
        }

        [Fact]
        public void Unit_GuardstoneBlueTintLightAndColliderConstants()
        {
            // 模型锚点：原版 prefab 名 + 子物体名 + 发光材质特征
            Assert.Equal("guard_stone", AltarRingTowerRules.GuardstonePrefabName);
            Assert.Equal("altar_guardstone", AltarRingTowerRules.GuardstoneObjectName);
            Assert.Equal("OdenGlow", AltarRingTowerRules.GuardstoneGlowMaterialToken);

            // 石身蓝基色 (0.42, 0.62, 1.00)
            Assert.Equal(0.42f, AltarRingTowerRules.StoneBlueR);
            Assert.Equal(0.62f, AltarRingTowerRules.StoneBlueG);
            Assert.Equal(1.00f, AltarRingTowerRules.StoneBlueB);

            // 符文发光亮蓝 (0.25, 0.60, 1.40)
            Assert.Equal(0.25f, AltarRingTowerRules.RuneEmissionR);
            Assert.Equal(0.60f, AltarRingTowerRules.RuneEmissionG);
            Assert.Equal(1.40f, AltarRingTowerRules.RuneEmissionB);

            // 点光源：石身中部 y≈0.80，range 8，色 (0.45,0.85,1)，natural?1.4:1.0
            Assert.Equal(0.80f, AltarRingTowerRules.LightLocalY);
            Assert.Equal(0.45f, AltarRingTowerRules.LightColorR);
            Assert.Equal(0.85f, AltarRingTowerRules.LightColorG);
            Assert.Equal(1.00f, AltarRingTowerRules.LightColorB);
            Assert.Equal(8f, AltarRingTowerRules.LightRange);
            Assert.Equal(1.4f, AltarRingTowerRules.NaturalLightIntensity);
            Assert.Equal(1.0f, AltarRingTowerRules.PieceLightIntensity);

            // 碰撞口径（2026-12-25 尘拍板）：交互碰撞改成原版守护石同款 MeshCollider；旧 BoxCollider 常量降级为兜底盒：
            // size=(1.3, 1.7, 1.3)、center=(0, 0.85, 0) → 底 0 顶 1.7（仅守护石取件/构建失败时回退用）
            Assert.Equal(0.6f, AltarRingTowerRules.GuardstoneNodeScale, 4);   // 原版 guard_stone/new/default localScale，碰撞与视觉同口径
            Assert.Equal(0.85f, AltarRingTowerRules.FallbackColliderCenterY);
            Assert.Equal(1.3f, AltarRingTowerRules.FallbackColliderSizeXZ);
            Assert.Equal(1.7f, AltarRingTowerRules.FallbackColliderSizeY);
            float fallbackBottom = AltarRingTowerRules.FallbackColliderCenterY - AltarRingTowerRules.FallbackColliderSizeY * 0.5f;
            float fallbackTop = AltarRingTowerRules.FallbackColliderCenterY + AltarRingTowerRules.FallbackColliderSizeY * 0.5f;
            Assert.Equal(0f, fallbackBottom, 4);
            Assert.Equal(1.7f, fallbackTop, 4);
            Assert.True(fallbackTop >= AltarRingTowerRules.GuardstoneHeight, "兜底盒顶需罩住守护石高 1.613m");
        }

        [Fact]
        public void SourceLock_AwakenAltar_UsesRingTowerGuardstoneAndDropsOldVisuals()
        {
            string altar = SourceLockKit.StripComments(ReadSource("src", "AwakenAltar.cs"));

            // 旧建模名全部归零（石台/符文柱/中心水晶）
            Assert.DoesNotContain("altar_base", altar);
            Assert.DoesNotContain("altar_rune_post_", altar);
            Assert.DoesNotContain("altar_rune_core", altar);
            Assert.DoesNotContain("altar_crystal", altar);
            Assert.DoesNotContain("CrystalObjectName", altar);
            Assert.DoesNotContain("FormMeshes.Crystal()", altar);
            Assert.DoesNotContain("crystal=", altar);

            // 中心模型改蓝化守护石；DescribeState 改为 model=guardstone/none
            Assert.Contains("AltarGuardstoneVisual.TryBuild(root.transform, root.layer)", altar);
            Assert.Contains("guardstone model unavailable, ring-only fallback", altar);
            Assert.Contains("\" model=\"", altar);
            Assert.Contains("\"guardstone\"", altar);

            // 六环统一走 SoulRingVisual.Create（双层材质/跟随 cfg 显示风格）
            Assert.Contains("SoulRingVisual.Create(", altar);
            Assert.Contains("DdAltarRingTower", altar);
            Assert.Contains("root.AddComponent<DdAltarRingTower>()", altar);
            // 不使用玩家身周环的既有控制器
            Assert.DoesNotContain("DdSoulRingOrbitController", altar);

            // 交互组件挂载行原文保留（AwakenAltarNamingLockTests 也钉这一行）
            Assert.Contains("root.AddComponent<DdAwakenAltar>();", altar);
        }

        [Fact]
        public void SourceLock_AwakenAltar_ColliderFromGuardstoneMesh_BoxOnlyAsFallback()
        {
            // 2026-12-25 尘拍板：天然祭坛的交互碰撞改成原版守护石同款 MeshCollider（由 AltarGuardstoneVisual 建在
            // altar_guardstone 子物体上）；根上的 BoxCollider 不再是主碰撞，只在「视觉子树里找不到任何 Collider」
            // （守护石 prefab 取件/构建失败）时才兜底，保证仍可悬停/按 E 交互。
            string altar = SourceLockKit.StripComments(ReadSource("src", "AwakenAltar.cs"));

            // ① 主路径不再无条件加盒：全文件仅 1 处 BoxCollider 且落在子物体 Collider 判空的守卫块里
            Assert.Equal(1, CountOf(altar, "root.AddComponent<BoxCollider>()"));
            string fallback = SourceLockKit.ExtractBracedBlockAfter(
                altar,
                "if (root.GetComponentInChildren<Collider>(true) == null)",
                "兜底盒守卫");
            Assert.Contains("root.AddComponent<BoxCollider>()", fallback);
            Assert.Contains("AltarRingTowerRules.FallbackColliderCenterY", fallback);
            Assert.Contains("AltarRingTowerRules.FallbackColliderSizeXZ", fallback);
            Assert.Contains("AltarRingTowerRules.FallbackColliderSizeY", fallback);
            Assert.Contains("col.isTrigger = false;", fallback);
            Assert.Contains("guardstone collider missing, box fallback", fallback);
            // 旧常量名已删（防回潮到旧盒口径）
            Assert.DoesNotContain("AltarRingTowerRules.ColliderCenterY", altar);
            Assert.DoesNotContain("AltarRingTowerRules.ColliderSizeXZ", altar);
            Assert.DoesNotContain("AltarRingTowerRules.ColliderSizeY", altar);

            // ② DescribeState 的 interactable 改找子物体碰撞（MeshCollider 挂在 altar_guardstone 子物体上，根上没有）
            Assert.Contains("altar.GetComponentInChildren<Collider>(true) != null", altar);
            Assert.DoesNotContain("altar.GetComponent<Collider>()", altar);
            Assert.Contains("interactable=", altar);
            Assert.Contains("rings=", altar);
        }

        [Fact]
        public void SourceLock_GuardstoneVisual_BlueClone_MeshColliderNoWard()
        {
            string model = SourceLockKit.StripComments(ReadSource("src", "AltarGuardstoneVisual.cs"));

            // 取件与 LOD0 网格/材质：只读 prefab 的 MeshFilter.sharedMesh + MeshRenderer.sharedMaterials，不实例化 prefab 子树
            Assert.Contains("VanillaAssetLookup.Resolve(AltarRingTowerRules.GuardstonePrefabName)", model);
            Assert.Contains("GetComponentsInChildren<MeshFilter>(true)", model);
            Assert.Contains("filter.sharedMesh = mesh;", model);
            Assert.Contains("sourceRenderer.sharedMaterials", model);
            Assert.DoesNotContain("Instantiate(", model);
            Assert.DoesNotContain("LODGroup", model);

            // 2026-12-25 尘拍板：交互碰撞改成原版守护石同款 MeshCollider（照抄 guard_stone/new/default 节点）——
            // sharedMesh=原版守护石网格、非 trigger；该节点 localScale 已 = 0.6（同原版）
            // 凸包口径（2026-12-25 复核原版 guard_stone prefab）：原版 MeshCollider 字段 m_Convex=True 是凸包，
            // 不是非凸 ⇒ 这里必须 convex=true 才是「守护石同款」，且凸包才能被原版放置流程正常处理
            Assert.Contains("MeshCollider collider = go.AddComponent<MeshCollider>();", model);
            Assert.Contains("collider.sharedMesh = mesh;", model);
            Assert.Contains("collider.convex = true;", model);
            Assert.DoesNotContain("collider.convex = false;", model);
            Assert.Contains("collider.isTrigger = false;", model);
            // 仍然不挂 Ward / 不抄原版 guard_stone/PlayerBase 的守护领域触发球 / 不挂交互组件（交互组件只挂祭坛根）
            Assert.DoesNotContain("AddComponent<Ward>", model);
            Assert.DoesNotContain("SphereCollider", model);
            Assert.DoesNotContain("BoxCollider", model);
            Assert.DoesNotContain("DdAwakenAltar", model);

            // 材质必须克隆后再调（绝不改共享/原材质）
            Assert.Contains("new Material(src)", model);
            Assert.Contains("renderer.sharedMaterials = owned;", model);
            // 符文发光：_EmissionColor 改亮蓝 + 开 _EMISSION
            Assert.Contains("IsRuneGlowMaterial", model);
            Assert.Contains("mat.SetColor(\"_EmissionColor\", emission)", model);
            Assert.Contains("mat.EnableKeyword(\"_EMISSION\")", model);
            // 石身：去色贴图×蓝（isReadable → GetPixels32 → 新 Texture2D 缓存共用一份）；不可读回落 _Color 蓝乘
            Assert.Contains("TryGetBlueStoneTexture", model);
            Assert.Contains("source.isReadable", model);
            Assert.Contains("source.GetPixels32()", model);
            Assert.Contains("new Texture2D(source.width, source.height, TextureFormat.RGBA32, true)", model);
            Assert.Contains("\"dd_altar_guardstone_blue\"", model);
            Assert.Contains("tex.SetPixels32(outPx)", model);
            Assert.Contains("mat.SetColor(\"_Color\", blue)", model);
            Assert.Contains("fallback to _Color blue multiply", model);
            // 克隆材质归属回收组件（视觉根销毁时释放，绝不盲扫共享资产）
            Assert.Contains("DdAltarVisualLifetime", model);
            Assert.Contains("lifetime.Track(owned)", model);
            Assert.Contains("if (owned[i] != null) Destroy(owned[i]);", model);
        }

        [Fact]
        public void SourceLock_AwakenAltar_GuardstoneFallbackAndStalePinReconcile()
        {
            string altar = SourceLockKit.StripComments(ReadSource("src", "AwakenAltar.cs"));

            // 偏移回调 11f（距 StartTemple 中心 ≈15.6m）
            Assert.Contains("NaturalSpawnOffset = 11f", altar);

            // 取不到/异常降级：TryBuild 失败只告警并继续（仅环塔），不抛不崩
            Assert.Contains("if (!AltarGuardstoneVisual.TryBuild(root.transform, root.layer))", altar);
            Assert.Contains("DouluoPlugin.Log.LogWarning(\"[Altar] guardstone model unavailable, ring-only fallback: \" + name);", altar);

            // 旧 pin 清理：只动同名同型 Icon3；反射取私有 m_pins；m_pos 可写；移除走原版 RemovePin
            Assert.Contains("typeof(Minimap).GetField(\"m_pins\"", altar);
            Assert.Contains("pin.m_type != Minimap.PinType.Icon3", altar);
            Assert.Contains("string.Equals(pin.m_name ?? \"\", pinName, StringComparison.Ordinal)", altar);
            Assert.Contains("keeper.m_pos = pos;", altar);
            Assert.Contains("mm.RemovePin(pin);", altar);
            Assert.Contains("ReconcileStaleAltarPins(mm, L.T(\"altar_name\"), pos);", altar);
            Assert.Contains("s_pinUpdateRequiredField.SetValue(mm, true);", altar);
        }

        [Fact]
        public void SourceLock_AwakenAltar_RingStyleHotSwapReusesExistingSingleSource()
        {
            string altar = SourceLockKit.StripComments(ReadSource("src", "AwakenAltar.cs"));
            string visual = SourceLockKit.StripComments(ReadSource("src", "SoulRingVisual.cs"));

            // 唯一刷新入口仍在 SoulRingVisual（单源未动）
            Assert.Contains("public static bool RefreshFaceStyleOnModel(GameObject modelRoot)", visual);
            // 祭坛环 0.5s 巡检对每个环调既有刷新入口（与地面掉落盘同一套）
            Assert.Equal(1, CountOf(altar, "SoulRingVisual.RefreshFaceStyleOnModel(ring.gameObject);"));
            Assert.Equal(1, CountOf(altar, "AltarRingTowerRules.StyleRefreshIntervalSeconds"));
            Assert.Contains("_nextStyleRefresh = t + AltarRingTowerRules.StyleRefreshIntervalSeconds;", altar);

            // 必须在 DdAltarRingTower.Update 内驱动（每帧检查 0.5s 间隔 ⇒ 切换后 ≤0.5s 生效）
            string towerBody = SliceMethodBody(altar, "void Update()");
            Assert.False(string.IsNullOrEmpty(towerBody));
            Assert.Contains("if (t >= _nextStyleRefresh)", towerBody);
            Assert.Contains("SoulRingVisual.RefreshFaceStyleOnModel(ring.gameObject);", towerBody);

            // 不得在祭坛侧复制贴图选择/风格判定实现（风格解析点位数不得增加）
            Assert.DoesNotContain("PickFaceBodyTexture", altar);
            Assert.DoesNotContain("PickFaceGlowTexture", altar);
            Assert.DoesNotContain("SoulRingVisualStyleRules", altar);
            Assert.DoesNotContain("GetOrCreateFaceFull", altar);
            Assert.DoesNotContain("GetOrCreateFacePlain", altar);
        }

        [Fact]
        public void NegativeLock_GlobalYearColorSourceUntouched()
        {
            // 全局六档本体色真值：百万年 2026-12-24 改古铜金 #A96F16；其余五档不变
            Assert.Equal("E0EDFF", MonsterYearColorRules.RingBodyHex(10));
            Assert.Equal("F5CC1A", MonsterYearColorRules.RingBodyHex(100));
            Assert.Equal("941ACC", MonsterYearColorRules.RingBodyHex(1000));
            Assert.Equal("09060F", MonsterYearColorRules.RingBodyHex(10000));
            Assert.Equal("E00508", MonsterYearColorRules.RingBodyHex(100000));
            Assert.Equal("A96F16", MonsterYearColorRules.RingBodyHex(1000000));

            // 全局光晕色真源（MonsterYear.RingGlowColor）：十万年行未动，百万年行改古铜金亮线 #FFD86B
            string my = StripComments(ReadSource("src", "MonsterYear.cs"));
            Assert.Contains("if (year < 1000000) return new Color(1.00f, 0.16f, 0.10f, 0.68f);", my);
            Assert.Contains("return new Color(1.00f, 0.847f, 0.420f, 0.66f);", my);
        }

        private static string SliceMethodBody(string text, string signature)
        {
            int idx = text.IndexOf(signature, StringComparison.Ordinal);
            if (idx < 0) return "";
            int open = text.IndexOf('{', idx);
            if (open < 0) return "";
            int depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}')
                {
                    depth--;
                    if (depth == 0) return text.Substring(open, i - open + 1);
                }
            }
            return "";
        }

        private static string ToHex(float r, float g, float b)
        {
            return Hex(r) + Hex(g) + Hex(b);
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static string Hex(float v)
        {
            double scaled = Math.Clamp((double)v, 0.0, 1.0) * 255.0;
            int i = (int)Math.Round(scaled, MidpointRounding.ToEven);
            if (i < 0) i = 0;
            if (i > 255) i = 255;
            return i.ToString("X2", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
