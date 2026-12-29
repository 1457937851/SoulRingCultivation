using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 面纹「完整版」族（精修 5/7，原「试一下完整版」实验开关；2026-12-01 已升级为玩家可选的显示风格）的三类锁：
    //   ① 预算类：151 texel 径向排布、饰件数与尺寸、字号 ≥2 texel、叶刃尖端 ≤0.995、叶刃/钩瓣尺寸；
    //   ② glow 对齐类：新族 rim 必须等于主环双粗线中点（绝不复用旧族 0.778 死值），旧族参数原样保留；
    //   ③ 源码锁类：**选族唯一入口 = 三个选择器**（只经 PickFace* / PickGround* 进入悬浮/浮起/落地路径），
    //      掉落物路径（Create）也按风格取族（新版完整版盘 / 经典旧面纹盘），新旧两族缓存互不相干，旧 Face* 函数零改动；
    //      常量 FaceFullPatternEnabled 已退役删除，选族改由 cfg [魂环] 显示风格 驱动（风格判定的完整锁在
    //      tests/SoulRingVisualStyleRulesTests.cs，本件只保证「旧开关不再回来」）。
    // 为什么这些只能靠读源码：图案生成在 Unity 层（src/SoulRingVisual.cs），xUnit 只引用 src/Core，跑不了贴图；
    // 本仓范式（见 tests/SoulRingGroundBandRulesTests.cs）就是「值类断言进 Core、调用点断言读源码」。
    public sealed class SoulRingFaceFullPatternTests
    {
        // 贴图 1024² ⇒ 径向 512 texel / 单位半径；1 texel = 1/512 = 0.001953
        private const float TexelPerUnit = 512f;
        private const float Tol = 1e-4f;

        // ---- ① 预算类 ----
        [Fact]
        public void FaceFullRadialBudget_MatchesDesignedTexelLayout()
        {
            string visual = ReadSource("src", "SoulRingVisual.cs");
            float minR = ExtractConstFloat(visual, "FaceFullMinR");
            float maxR = ExtractConstFloat(visual, "FaceFullMaxR");

            // 带窗与径向预算：0.995 − 0.700 = 0.295 → 151.0 texel（落地态桶 0/3 只有 45/14.6 texel）
            Assert.InRange(minR, 0.70f - Tol, 0.70f + Tol);
            Assert.InRange(maxR, 0.995f - Tol, 0.995f + Tol);
            Assert.InRange((maxR - minR) * TexelPerUnit, 151f, 152f);
            // 贴图可见上限红线（与旧族/地面族同一条纪律）
            Assert.True(maxR < 0.995f + 1e-6f, "面纹完整版带窗越过 0.995 贴图可见上限");

            // 全部径向层位必须落在带窗内、且严格由内到外递增（层序不许串位）
            string[] ordered =
            {
                "FaceFullInnerGuardR", "FaceFullTextAR0", "FaceFullTextAR1", "FaceFullInnerLineAR", "FaceFullInnerLineBR",
                "FaceFullStarBandC", "FaceFullMidLineR", "FaceFullMainRingR0", "FaceFullMainRingR1", "FaceFullIrisBandC",
                "FaceFullOuterLineAR", "FaceFullOuterLineBR", "FaceFullTextBR0", "FaceFullTextBR1",
                // 精修 7：叶刃基部 0.9180 落在文字弧 B 之外、外护边双收边之内（叶从护边里长出来）
                "FaceFullLeafBaseR", "FaceFullGuardR",
                "FaceFullGuardLineR", "FaceFullLeafTipR",
            };
            float prev = minR;
            foreach (string name in ordered)
            {
                float v = ExtractConstFloat(visual, name);
                Assert.InRange(v, minR, maxR);
                Assert.True(v > prev, "层位未由内到外递增：" + name + " = " + v + "（前一层 " + prev + "）");
                prev = v;
            }

            // 层厚按 texel 定义（不是凭感觉）：主结构线 ≥2 texel、主环 4 texel、外护边 5 texel
            Assert.InRange(ExtractConstFloat(visual, "FaceFullLineTexels"), 2f, 4f);
            Assert.InRange(ExtractConstFloat(visual, "FaceFullMainRingTexels"), 3.5f, 5f);
            Assert.InRange(ExtractConstFloat(visual, "FaceFullGuardTexels"), 4.5f, 6f);
            Assert.InRange(ExtractConstFloat(visual, "FaceFullInnerGuardTexels"), 2f, 4f);
            Assert.InRange(ExtractConstFloat(visual, "FaceFullGuardLineTexels"), 2f, 3.5f);
            // 硬边 AA 恒为 1 texel（表达式常量，按源码字面锁：改分母即改 AA 尺度，必须同步复核对账）
            Assert.Contains("private const float FaceFullAa = 1f / 512f;", visual);
            Assert.Contains("private const float FaceFullTexel = 1f / 512f;", visual);

            // 饰件密度与尺寸：两档 40 / 32；饰件弧向半长必须小于半个节距弧长（否则相邻饰件互相咬）
            Assert.Equal(40f, ExtractConstFloat(visual, "FaceFullStarCount"));
            Assert.Equal(32f, ExtractConstFloat(visual, "FaceFullIrisCount"));
            float starC = ExtractConstFloat(visual, "FaceFullStarBandC");
            float irisC = ExtractConstFloat(visual, "FaceFullIrisBandC");
            float starArc = ExtractConstFloat(visual, "FaceFullStarArcHalf");
            float irisArc = ExtractConstFloat(visual, "FaceFullIrisArcHalf");
            float starPitchArc = starC * (float)(Math.PI * 2.0 / 40.0);
            float irisPitchArc = irisC * (float)(Math.PI * 2.0 / 32.0);
            Assert.True(starArc * 2f < starPitchArc, "内星芒弧向全宽越过节距（相邻饰件会咬在一起）");
            Assert.True(irisArc * 2f < irisPitchArc, "外星芒弧向全宽越过节距（相邻饰件会咬在一起）");
            // 饰件必须「大于线宽」：径向全高 ≥ 主结构线厚的 4 倍
            float radialHalf = ExtractConstFloat(visual, "FaceFullStarRadialHalf");
            Assert.True(radialHalf * 2f >= ExtractConstFloat(visual, "FaceFullLineTexels") / TexelPerUnit * 4f,
                "饰件径向尺寸不足线宽的 4 倍，读不出「饰件大于线」的参考图气质");

            // 符文文字弧：字高 ≥ 2 texel（简报硬底限），实际 8.4 / 7.4 texel
            float textAH = (ExtractConstFloat(visual, "FaceFullTextAR1") - ExtractConstFloat(visual, "FaceFullTextAR0")) * TexelPerUnit;
            float textBH = (ExtractConstFloat(visual, "FaceFullTextBR1") - ExtractConstFloat(visual, "FaceFullTextBR0")) * TexelPerUnit;
            Assert.InRange(textAH, 2f, 40f);
            Assert.InRange(textBH, 2f, 40f);
            Assert.Equal(72f, ExtractConstFloat(visual, "FaceFullTextACells"));
            Assert.Equal(96f, ExtractConstFloat(visual, "FaceFullTextBCells"));

            // ⑩ 叶刃（精修 7：参考图最外围「嵌套双轮廓细长叶刃 + 基部两片钩瓣」，取代枪身 + 矩形横档）
            float tip = ExtractConstFloat(visual, "FaceFullLeafTipR");
            Assert.True(tip <= 0.995f, "叶刃尖端越过 0.995 会被窗口截成平头");
            float leafBase = ExtractConstFloat(visual, "FaceFullLeafBaseR");
            Assert.True(tip > leafBase);

            // 与文字弧 B / 外护边的位置关系（叶基压在文字弧之外、贴着护边；钩瓣允许压在护边线区）
            float textB1 = ExtractConstFloat(visual, "FaceFullTextBR1");
            float guardRingR = ExtractConstFloat(visual, "FaceFullGuardR");
            float guardLineR = ExtractConstFloat(visual, "FaceFullGuardLineR");
            Assert.True(leafBase >= textB1, "叶基压在文字弧 B 之内（会与符文打架）");
            Assert.True(leafBase <= guardRingR, "叶基没有压到外护边附近（悬空在外护边之外）");
            Assert.True(guardLineR > guardRingR, "外护边双收边顺序反了（细线应在粗线之外）");

            // 叶宽与比例：最宽处全宽 14–18 texel；「峰→尖端」长度 / 最宽半宽 ≈ 3.7（读参考图量得 167px/45px，即 2.8:1 长宽比）
            float leafFullTx = ExtractConstFloat(visual, "FaceFullLeafHalfWidthMax") * 2f * TexelPerUnit;
            Assert.InRange(leafFullTx, 14f, 18f);
            float bodyT0 = ExtractConstFloat(visual, "FaceFullLeafBodyT0");
            const float profilePeakT = 0.2530f;    // 剖面峰值位置（与 FaceFullLeafProfilePeak 同一组参数扫点求得）
            float peakT = bodyT0 + profilePeakT * (1f - bodyT0);
            float peakToTipTx = (1f - peakT) * (tip - leafBase) * TexelPerUnit;
            Assert.InRange(peakToTipTx / (leafFullTx * 0.5f), 3.0f, 4.2f);
            // 剖面归一化：FaceFullLeafHalfWidthMax 必须真的是「最宽处半宽」（否则实际最宽只有 0.75 倍，读成瘦三角）
            Assert.InRange(ExtractConstFloat(visual, "FaceFullLeafProfilePeak"), 0.70f, 0.80f);

            // 嵌套双层描边中空：内叶 0.55–0.65 缩放、轴向两端内缩、单层 stroke 1.5–2.5 texel
            Assert.InRange(ExtractConstFloat(visual, "FaceFullLeafInnerScale"), 0.55f, 0.65f);
            Assert.InRange(ExtractConstFloat(visual, "FaceFullLeafInnerT0"), 0.02f, 0.20f);
            Assert.InRange(ExtractConstFloat(visual, "FaceFullLeafInnerT1"), 0.80f, 0.96f);
            Assert.InRange(ExtractConstFloat(visual, "FaceFullLeafStrokeTexels"), 1.5f, 2.5f);

            // 基部钩瓣（圆弧带，不是矩形横档）：半径 8–14 texel、厚 2–3 texel、角度窗口落在 (0°,180°)、
            // 钩尾半径必须仍 ≥ 文字弧 B 上沿（钩进文字带就与符文打架）
            float hookR = ExtractConstFloat(visual, "FaceFullLeafHookRadius");
            Assert.InRange(hookR * TexelPerUnit, 8f, 14f);
            Assert.InRange(ExtractConstFloat(visual, "FaceFullLeafHookTexels"), 2f, 3f);
            float ha0 = ExtractConstFloat(visual, "FaceFullLeafHookA0Deg");
            float ha1 = ExtractConstFloat(visual, "FaceFullLeafHookA1Deg");
            Assert.InRange(ha0, 5f, 40f);
            Assert.InRange(ha1, 80f, 120f);
            Assert.True(ha1 > ha0, "钩瓣角度窗口反了");
            float hookCu = ExtractConstFloat(visual, "FaceFullLeafHookCenterU");
            float hookInnerEnd = leafBase + hookCu + hookR * (float)Math.Cos(ha1 * Math.PI / 180.0);
            Assert.True(hookInnerEnd >= textB1, "钩瓣末端钩进文字弧 B（会与符文打架）");
            Assert.True(leafBase + hookCu + hookR * (float)Math.Cos(ha0 * Math.PI / 180.0) < tip);

            // 叶刃造型源码锁：外叶 + 内叶（嵌套）+ 两片钩瓣都在；描边中空、钩瓣是圆弧带
            string leafBody = SliceMethodBody(visual, "private static float FaceFullLeafBlades(");
            Assert.Contains("FaceFullLeafOutline(u, vAbs, len, FaceFullLeafHalfWidthMax,", leafBody);
            Assert.Contains("float wInner = FaceFullLeafHalfWidthMax * FaceFullLeafInnerScale;", leafBody);
            Assert.Contains("FaceFullLeafHook(u, v, 1f)", leafBody);
            Assert.Contains("FaceFullLeafHook(u, v, -1f)", leafBody);
            Assert.DoesNotContain("GroundHardPetal", leafBody);
            string leafOutline = SliceMethodBody(visual, "private static float FaceFullLeafOutline(");
            Assert.Contains("float d = Mathf.Abs(vAbs - w);", leafOutline);
            Assert.Contains("(strokeHalf - d) / FaceFullAa", leafOutline);
            string leafHook = SliceMethodBody(visual, "private static float FaceFullLeafHook(");
            Assert.Contains("float dRad = Mathf.Min(rad - R, R + thick - rad);", leafHook);
            Assert.Contains("float dArc = dAngDeg * Mathf.Deg2Rad * R;", leafHook);

            // 精修 7 删除项：8 根贯穿长针整体移除，长针/枪格常量与函数均不得复活
            Assert.DoesNotContain("FaceFullNeedle", visual);
            Assert.DoesNotContain("NeedleR0", visual);
            Assert.DoesNotContain("FaceFullSpear", visual);

            // 两档 alpha 纪律：主结构 1.0 / 饰件（含文字）0.7；曾经声明的「淡底衬 FaceFullAlphaFaint」全族零消费，已删
            Assert.InRange(ExtractConstFloat(visual, "FaceFullAlphaMain"), 0.99f, 1.01f);
            Assert.InRange(ExtractConstFloat(visual, "FaceFullAlphaOrnament"), 0.60f, 0.80f);
            Assert.DoesNotContain("FaceFullAlphaFaint", visual);
        }

        // ---- ② glow 对齐类 ----
        [Fact]
        public void FaceFullGlow_RimAlignsWithMainRingAndKeepsOldFamilyParams()
        {
            string visual = ReadSource("src", "SoulRingVisual.cs");
            float ringR0 = ExtractConstFloat(visual, "FaceFullMainRingR0");
            float ringR1 = ExtractConstFloat(visual, "FaceFullMainRingR1");
            float rim = ExtractConstFloat(visual, "FaceFullGlowRimCenter");

            // ★ 新族 rim 必须等于主环双粗线中点（这是本轮工单的硬要求：不许复用旧族 0.778 死值）
            Assert.InRange(rim, (ringR0 + ringR1) * 0.5f - Tol, (ringR0 + ringR1) * 0.5f + Tol);
            Assert.True(rim > ringR0 && rim < ringR1, "新族 glow rim 必须落在主环双粗线之间");

            // 硬切留在主环之外、且远小于贴图可见上限（绝不外溢成光晕裙）
            float cut = ExtractConstFloat(visual, "FaceFullGlowHardCut");
            Assert.True(cut > ringR1 + 0.02f, "锐核硬切必须离开主环 ≥0.02（否则主环外沿被切成硬边）");
            Assert.True(cut < 0.995f);
            float bloomCut = ExtractConstFloat(visual, "FaceFullGlowBloomHardCut");
            Assert.True(bloomCut > cut && bloomCut < 0.995f);
            // σ 必须远小于带窗（否则整盘发白）：锐核 σ ≤ 0.02、宽晕 σ ≤ 0.05
            Assert.InRange(ExtractConstFloat(visual, "FaceFullGlowSigma"), 0.004f, 0.02f);
            Assert.InRange(ExtractConstFloat(visual, "FaceFullGlowBloomSigma"), 0.01f, 0.05f);
            Assert.InRange(ExtractConstFloat(visual, "FaceFullGlowPeak"), 0.05f, 0.30f);
            Assert.InRange(ExtractConstFloat(visual, "FaceFullGlowBloomPeak"), 0.01f, 0.15f);
            // 锐核峰值必须高于宽晕（否则没有「过曝芯」）
            Assert.True(ExtractConstFloat(visual, "FaceFullGlowPeak") > ExtractConstFloat(visual, "FaceFullGlowBloomPeak"));

            // 旧族 glow 参数原样保留（经典风格与「切回旧面纹」都靠它）
            Assert.Equal(0.778f, ExtractConstFloat(visual, "GlowRimCenter"));
            Assert.Equal(0.008f, ExtractConstFloat(visual, "GlowRimSigma"));
            Assert.Equal(0.12f, ExtractConstFloat(visual, "GlowRimPeak"));
            Assert.Equal(0.820f, ExtractConstFloat(visual, "GlowHardCutR"));
            // 两族共用同一个参数化高斯（不各写一套）
            Assert.Contains("private static float ComputeGlowIntensity(float r, float rimCenter, float sigma, float peak, float hardCut)", visual);
            string fullGlow = SliceMethodBody(visual, "private static Texture2D BuildFaceFullGlowTexture(");
            Assert.Contains("float rim = FaceFullGlowRimCenter", fullGlow);
            Assert.Contains("ComputeGlowIntensity(r, rim, FaceFullGlowSigma, FaceFullGlowPeak, FaceFullGlowHardCut)", fullGlow);
            Assert.Contains("ComputeGlowIntensity(r, rim, FaceFullGlowBloomSigma", fullGlow);
        }

        // ---- ③ 源码锁：开关隔离 ----
        [Fact]
        public void SourceLock_FaceFullSwitchIsolatesDropItemPathAndKeepsOldFamily()
        {
            string visual = ReadSource("src", "SoulRingVisual.cs");
            string ringItem = ReadSource("src", "RingItemVisual.cs");

            // ∎ 旧开关已退役：常量 FaceFullPatternEnabled 从源码里彻底删除（不是改成 false），
            //   选族现在只由 cfg [魂环] 显示风格 决定（见 tests/SoulRingVisualStyleRulesTests.cs）。
            Assert.DoesNotContain("FaceFullPatternEnabled", visual);

            // picker 是风格判定的唯一作用点，且三态分支各自指向三族（经典 = 完全回旧族，素阵 = FacePlain 族，
            //   新版 = FaceFull 族）。第 3 轮升级后判定入口是 Core 的三态 ResolveStyle（不是旧的布尔 IsClassic）。
            string pickBody = SliceMethodBody(visual, "public static Texture2D PickFaceBodyTexture(");
            string pickGlow = SliceMethodBody(visual, "public static Texture2D PickFaceGlowTexture(");
            Assert.Contains("SoulRingVisualStyleRules.ResolveStyle(DouluoPlugin.RingVisualStyle)", pickBody);
            Assert.Contains("GetOrCreateBodyTexture(0)", pickBody);
            Assert.Contains("GetOrCreateFacePlainBodyTexture()", pickBody);
            Assert.Contains("GetOrCreateFaceFullBodyTexture()", pickBody);
            Assert.Contains("SoulRingVisualStyleRules.ResolveStyle(DouluoPlugin.RingVisualStyle)", pickGlow);
            Assert.Contains("GetOrCreateGlowTexture(0)", pickGlow);
            Assert.Contains("GetOrCreateFacePlainGlowTexture()", pickGlow);
            Assert.Contains("GetOrCreateFaceFullGlowTexture()", pickGlow);

            // 悬浮（SyncOrbitState 面纹分支）与浮起（SyncFloatUpState）只经 picker 取面纹贴图；
            // 这两处已不再直接 GetOrCreateBodyTexture/GlowTexture（旧族取用全部收口到 picker）
            foreach (string sig in new[] { "private void SyncOrbitState(", "private void SyncFloatUpState(" })
            {
                string body = SliceMethodBody(visual, sig);
                Assert.Contains("SoulRingVisual.PickFaceBodyTexture()", body);
                Assert.Contains("SoulRingVisual.PickFaceGlowTexture()", body);
                Assert.DoesNotContain("GetOrCreateBodyTexture(", body);
                Assert.DoesNotContain("GetOrCreateGlowTexture(", body);
            }

            // ★ 掉落物盘面跟随显示风格（2026-12-01 第 2 轮尘拍板）：RingItemVisual 走 Create(year, 0.70f)；
            //   Create 只经选择器取族（新版 = 完整版盘 / 经典 = 旧面纹盘），不得直取任一族的缓存。
            //   （上一单的「掉落物恒旧族」断言已按尘的拍板反转，历史口径见本件 header 注释）
            Assert.Contains("SoulRingVisual.Create(year, 0.70f)", ringItem);
            string createBlock = SliceMethodBody(visual,
                "public static GameObject Create(Color bodyColor, Color glowColor, float radius, int ringIndex)");
            Assert.Contains("PickFaceBodyTexture()", createBlock);
            Assert.Contains("PickFaceGlowTexture()", createBlock);
            Assert.DoesNotContain("GetOrCreateBodyTexture(", createBlock);
            Assert.DoesNotContain("GetOrCreateGlowTexture(", createBlock);
            // 直接拿新族缓存/旧族缓存都算越权：选族只能经 Picker（与「同语义两处各写」同一纪律）
            Assert.DoesNotContain("GetOrCreateFaceFull", createBlock);

            // 新旧缓存互不相干：新族用独立字段，旧取用函数里不得出现新缓存
            Assert.Contains("private static Texture2D s_faceFullBodyTex;", visual);
            Assert.Contains("private static Texture2D s_faceFullGlowTex;", visual);
            string oldBody = SliceMethodBody(visual, "public static Texture2D GetOrCreateBodyTexture(int ringIndex)");
            string oldGlow = SliceMethodBody(visual, "public static Texture2D GetOrCreateGlowTexture(int ringIndex)");
            Assert.Contains("s_faceBodyTex", oldBody);
            Assert.DoesNotContain("s_faceFull", oldBody);
            Assert.Contains("s_faceGlowTex", oldGlow);
            Assert.DoesNotContain("s_faceFull", oldGlow);
            string newBody = SliceMethodBody(visual, "public static Texture2D GetOrCreateFaceFullBodyTexture(");
            string newGlow = SliceMethodBody(visual, "public static Texture2D GetOrCreateFaceFullGlowTexture(");
            Assert.Contains("s_faceFullBodyTex", newBody);
            Assert.DoesNotContain("s_faceBodyTex", newBody);
            Assert.Contains("s_faceFullGlowTex", newGlow);
            Assert.DoesNotContain("s_faceGlowTex", newGlow);

            // ★ 旧面纹族零改动：旧合成函数仍是原来那 9 层、且完全不认识新族；新族函数也不回头改旧常量
            string oldCompose = SliceMethodBody(visual, "private static float ComputeBodyIntensity(");
            foreach (string layer in new[]
            {
                "GaussLine(r, FaceInnerRingA", "GaussLine(r, FaceInnerRingB", "MainBandFace(r)", "WeaveLines(r, theta)",
                "FaceNodes(r, theta)", "FaceSwords(r, theta)", "FaceTrefoils(x, y, theta)",
                "GaussLine(r, FaceOuterRingCenter", "FaceRuneBand(r, theta)",
            })
            {
                Assert.Contains(layer, oldCompose);
            }
            Assert.DoesNotContain("FaceFull", oldCompose);
            string oldBuild = SliceMethodBody(visual, "private static Texture2D BuildFaceBodyTexture(");
            Assert.Contains("ComputeBodyIntensity(r, theta)", oldBuild);
            Assert.DoesNotContain("FaceFull", oldBuild);
            // 旧族关键常量逐项钉死（经典风格逐像素不变的锚点）
            Assert.Equal(0.715f, ExtractConstFloat(visual, "FaceInnerRingA"));
            Assert.Equal(0.735f, ExtractConstFloat(visual, "FaceInnerRingB"));
            Assert.Equal(0.765f, ExtractConstFloat(visual, "FaceMainBandR0"));
            Assert.Equal(0.790f, ExtractConstFloat(visual, "FaceMainBandR1"));
            Assert.Equal(0.775f, ExtractConstFloat(visual, "FaceNodeRadius"));
            Assert.Equal(0.885f, ExtractConstFloat(visual, "FaceSwordCenter"));
            Assert.Equal(0.818f, ExtractConstFloat(visual, "FaceOuterRingCenter"));
            Assert.Equal(0.830f, ExtractConstFloat(visual, "FaceRuneBandR0"));
            Assert.Equal(0.875f, ExtractConstFloat(visual, "FaceRuneBandR1"));
            Assert.Equal(0.70f, ExtractConstFloat(visual, "FaceBodyMinR"));
            Assert.Equal(0.995f, ExtractConstFloat(visual, "FaceBodyMaxR"));
            Assert.Equal(48f, ExtractConstFloat(visual, "FaceRuneSectors"));

            // 落地常驻态（精修 4）零改动：关键常量仍在原值、地面族缓存仍是自己的
            Assert.Equal(-0.08f, ExtractConstFloat(visual, "GroundRailInnerNu"));
            Assert.Equal(0.16f, ExtractConstFloat(visual, "GroundRailOuterNu"));
            Assert.Equal(0.76f, ExtractConstFloat(visual, "GroundOuterGuardNu"));
            Assert.Contains("GroundStarCount = SoulRingGroundBandRules.StarCount", visual);
            Assert.Contains("s_groundBodyTexByBucket", visual);
            Assert.Contains("s_groundGlowTexByBucket", visual);
            // 悬浮几何红线
            Assert.Equal(0.80f, ExtractConstFloat(visual, "BandCenterNorm"));
            Assert.Equal(0.90f, ExtractConstFloat(visual, "GroundBandCenterNorm"));
            Assert.Equal(0.92f, ExtractConstFloat(visual, "GroundSwitchCollapseThreshold"));

            // 新族体纹理采样参数：Trilinear + mipmap + aniso ≥ 8
            string fullBodyBuild = SliceMethodBody(visual, "private static Texture2D BuildFaceFullBodyTexture(");
            Assert.Contains("tex.filterMode = FilterMode.Trilinear", fullBodyBuild);
            Assert.Contains("TextureFormat.RGBA32, true", fullBodyBuild);
            Assert.True(ExtractConstFloat(fullBodyBuild, "anisoLevel") >= 8f, "面纹完整版体纹理 anisoLevel 低于 8");
            string fullGlowBuild = SliceMethodBody(visual, "private static Texture2D BuildFaceFullGlowTexture(");
            Assert.Contains("tex.filterMode = FilterMode.Trilinear", fullGlowBuild);
            Assert.Contains("TextureFormat.RGBA32, true", fullGlowBuild);
            Assert.True(ExtractConstFloat(fullGlowBuild, "anisoLevel") >= 8f, "面纹完整版 glow 纹理 anisoLevel 低于 8");

            // 完整版图案合成里不得出现年份色（颜色只由 MonsterYear 在材质层染，贴图只写 Alpha）
            string fullCompose = SliceMethodBody(visual, "private static float ComputeFaceFullIntensity(");
            Assert.DoesNotContain("MonsterYear", fullCompose);
            Assert.DoesNotContain("RingBodyColor", fullCompose);
        }

        // ---- 辅助（范式同 tests/SoulRingGroundBandRulesTests.cs：路径靠 [CallerFilePath]，dotnet test 的 CWD 在 bin） ----
        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string SliceMethodBody(string source, string signature)
        {
            int at = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "源码里找不到方法签名（改名/搬走后必须同步更新本源码锁）：" + signature);
            int openBrace = source.IndexOf('{', at);
            string body = SliceBracedBlock(source, openBrace);
            Assert.False(string.IsNullOrEmpty(body), "方法体切不出来（花括号不平衡）：" + signature);
            return body;
        }

        /// <summary>从 openBraceIdx 处的 '{' 按花括号配平切出整块（含首尾括号）；委托 tests/SourceLockKit.cs 单源（跳过字符串/char/注释里的花括号，不再依赖「本方法体内没有带裸花括号的字符串」这种假设）。</summary>
        private static string SliceBracedBlock(string source, int openBraceIdx)
        {
            return SourceLockKit.SliceBracedBlock(source, openBraceIdx);
        }

        private static float ExtractConstFloat(string source, string name)
        {
            Match m = Regex.Match(source, @"\b" + Regex.Escape(name) + @"\s*=\s*(-?[0-9]+(?:\.[0-9]+)?)f?\s*;");
            Assert.True(m.Success, "源码里找不到常量 " + name + "（本源码锁依赖它，改名请同步更新）");
            return float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
