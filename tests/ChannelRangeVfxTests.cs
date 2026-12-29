using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 伤害范围可视化波次 G4（R3 / D4「引导双层诚实指示」）· 纯函数层回归锁。
    ///
    /// 锁的是进度换算的两条铁律（规格书 §5-G4 验收「progress 纯函数锁」）：
    ///   ① 输出恒在 [0,1]（负 elapsed / 超额 count 都钳进来）；
    ///   ② **垃圾输入回 0，绝不谎报满进度**（maxDuration ≤ 0 / NaN / Infinity、elapsed NaN、
    ///      maxCount ≤ 0 一律 0f）——谎报 1.0 会让内圈冒充「已经长满」，那是「所见即所伤」的反面。
    /// 每例配**强制分歧断言**（该例的鉴别力必须当场可见，不许只看「等值」就过）。
    /// </summary>
    public sealed class ChannelRangeProgressTests
    {
        // ------------------------------------------------------------------------------------------
        // 秒数态（斧刃风暴 / 工坊自定义引导技）
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void ProgressFromElapsed_IsLinearInTheMiddle()
        {
            Assert.Equal(0.5f, ChannelRangeRules.ProgressFromElapsed(3f, 6f), 6);
            Assert.Equal(0.25f, ChannelRangeRules.ProgressFromElapsed(1f, 4f), 6);
            Assert.Equal(0.75f, ChannelRangeRules.ProgressFromElapsed(9f, 12f), 6);

            // 强制分歧：换一个时长就必须换一个值（防止实现把分母写死成某个常量）
            Assert.NotEqual(ChannelRangeRules.ProgressFromElapsed(3f, 6f),
                ChannelRangeRules.ProgressFromElapsed(3f, 12f));
        }

        [Fact]
        public void ProgressFromElapsed_ClampsToUnitRange()
        {
            Assert.Equal(0f, ChannelRangeRules.ProgressFromElapsed(0f, 6f));
            Assert.Equal(0f, ChannelRangeRules.ProgressFromElapsed(-4f, 6f));   // 负 elapsed（时钟回拨/快照错位）
            Assert.Equal(1f, ChannelRangeRules.ProgressFromElapsed(6f, 6f));
            Assert.Equal(1f, ChannelRangeRules.ProgressFromElapsed(600f, 6f));  // 超时（到期帧同帧读）
            Assert.Equal(1f, ChannelRangeRules.ProgressFromElapsed(float.MaxValue, 6f));

            // 强制分歧：钳后仍必须落在带内，不许把 600/6=100 原样吐出去
            Assert.True(ChannelRangeRules.ProgressFromElapsed(600f, 6f) <= ChannelRangeRules.MaxProgress);
        }

        [Fact]
        public void ProgressFromElapsed_ReturnsZeroOnNonPositiveDuration()
        {
            // 时长未知 ⇒ 0，不是 1：未知不等于「已满」
            Assert.Equal(0f, ChannelRangeRules.ProgressFromElapsed(5f, 0f));
            Assert.Equal(0f, ChannelRangeRules.ProgressFromElapsed(5f, -3f));

            // 强制分歧：同一 elapsed 在「有真实时长」时必须给出非 0 值（证明上面的 0 来自时长退化而非实现恒 0）
            Assert.True(ChannelRangeRules.ProgressFromElapsed(5f, 10f) > 0f);
        }

        [Fact]
        public void ProgressFromElapsed_ReturnsZeroOnNonFiniteInputs()
        {
            Assert.Equal(0f, ChannelRangeRules.ProgressFromElapsed(float.NaN, 6f));
            Assert.Equal(0f, ChannelRangeRules.ProgressFromElapsed(float.PositiveInfinity, 6f));
            Assert.Equal(0f, ChannelRangeRules.ProgressFromElapsed(3f, float.NaN));
            Assert.Equal(0f, ChannelRangeRules.ProgressFromElapsed(3f, float.PositiveInfinity));
            Assert.Equal(0f, ChannelRangeRules.ProgressFromElapsed(3f, float.NegativeInfinity));

            // 强制分歧：正常输入不落在这条退化分支上
            Assert.NotEqual(0f, ChannelRangeRules.ProgressFromElapsed(3f, 6f));
        }

        [Fact]
        public void ProgressFromElapsed_IsMonotonicOverLifetime()
        {
            float prev = -1f;
            for (int i = 0; i <= 300; i++)
            {
                float t = i * 0.1f;   // 0..30s，最大时长 15s（斧刃风暴真实值）
                float p = ChannelRangeRules.ProgressFromElapsed(t, 15f);
                Assert.True(p >= prev - 1e-6f, "进度在 t=" + t + " 处回退了（内圈会缩水，视觉上等于「聚的剑变少」）");
                Assert.True(p >= 0f && p <= 1f);
                prev = p;
            }
        }

        // ------------------------------------------------------------------------------------------
        // 计数态（万剑归宗：已聚飞剑 / 上限）
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void ProgressFromCount_IsLinearInTheMiddle()
        {
            Assert.Equal(0f, ChannelRangeRules.ProgressFromCount(0, 12));
            Assert.Equal(0.5f, ChannelRangeRules.ProgressFromCount(6, 12), 6);
            Assert.Equal(1f / 3f, ChannelRangeRules.ProgressFromCount(4, 12), 6);

            // 强制分歧：上限不同则同一 count 结果不同（防上限写死）
            Assert.NotEqual(ChannelRangeRules.ProgressFromCount(4, 12),
                ChannelRangeRules.ProgressFromCount(4, 8));
        }

        [Fact]
        public void ProgressFromCount_ClampsToUnitRange()
        {
            Assert.Equal(1f, ChannelRangeRules.ProgressFromCount(12, 12));
            Assert.Equal(1f, ChannelRangeRules.ProgressFromCount(99, 12));   // 超上限（数据热改/扩容瞬间）
            Assert.Equal(0f, ChannelRangeRules.ProgressFromCount(-2, 12));   // 负计数（清表竞态）

            // 强制分歧：钳制边界必须真的生效
            Assert.True(ChannelRangeRules.ProgressFromCount(99, 12) <= ChannelRangeRules.MaxProgress);
        }

        [Fact]
        public void ProgressFromCount_ReturnsZeroOnNonPositiveMax()
        {
            Assert.Equal(0f, ChannelRangeRules.ProgressFromCount(5, 0));
            Assert.Equal(0f, ChannelRangeRules.ProgressFromCount(5, -2));

            // 强制分歧：上限有效时同一 count 必须非 0
            Assert.True(ChannelRangeRules.ProgressFromCount(5, 10) > 0f);
        }

        // ------------------------------------------------------------------------------------------
        // 垃圾输入总闸 + Clamp01 单源
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void Progress_NeverClaimsFullOnGarbageInputs()
        {
            // 「禁谎报满进度」是本片的第一验收条：任何退化输入都不得返回 1f
            float[] badDurations = { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            foreach (float bad in badDurations)
            {
                Assert.NotEqual(1f, ChannelRangeRules.ProgressFromElapsed(5f, bad));
            }
            Assert.NotEqual(1f, ChannelRangeRules.ProgressFromElapsed(float.NaN, 6f));
            Assert.NotEqual(1f, ChannelRangeRules.ProgressFromCount(5, 0));
            Assert.NotEqual(1f, ChannelRangeRules.ProgressFromCount(5, -1));
        }

        [Fact]
        public void Clamp01_HandlesNaNAsZero()
        {
            Assert.Equal(0f, ChannelRangeRules.Clamp01(float.NaN));
            Assert.Equal(0f, ChannelRangeRules.Clamp01(-0.5f));
            Assert.Equal(1f, ChannelRangeRules.Clamp01(1.5f));
            Assert.Equal(0.4f, ChannelRangeRules.Clamp01(0.4f), 6);

            // 强制分歧：NaN 与 0 同值但不同来源，另配一例证明非 NaN 的中间值不被抹平
            Assert.NotEqual(ChannelRangeRules.Clamp01(0.4f), ChannelRangeRules.Clamp01(float.NaN));
        }

        [Fact]
        public void VisualConstants_StayInSaneBand()
        {
            Assert.True(ChannelRangeRules.OuterAlpha > 0f && ChannelRangeRules.OuterAlpha < 1f,
                "外圈 alpha 必须在 (0,1)：1 会盖住地形，0 等于没画");
            Assert.True(ChannelRangeRules.InnerAlpha > 0f && ChannelRangeRules.InnerAlpha <= 1f);
            Assert.True(ChannelRangeRules.InnerAlpha >= ChannelRangeRules.OuterAlpha,
                "内圈（成长填充）应不弱于外圈，否则读不出「涨上来的那层」");
            // 线带造型常量属「瞄准预览 / 瞬时余留 / 引导指示器」三处共用的单源（G5 三份合一，
            // 真源迁到 AimFeedbackRules）；本类不再存副本，因此这里改钉单源常量 + 本类源码不再直写字面量。
            Assert.True(AimFeedbackRules.LineYSquash > 0f && AimFeedbackRules.LineYSquash < 1f);
            Assert.True(AimFeedbackRules.LineCrossHalfSpan > 0f);
            Assert.Equal(0f, ChannelRangeRules.MinProgress);
            Assert.Equal(1f, ChannelRangeRules.MaxProgress);
        }
    }

    /// <summary>
    /// G4 源码锁（规格书 §5-G4 验收全列）：基类访问器 / 三子类覆写 / 死读负向锁 / 快照存在性 /
    /// 生命周期 / 外层恒真 / 内层消费 progress / 落点同源 / 挂接点。
    ///
    /// 口径：宿主程序集引用 Unity，测试项目只编 Core ⇒ 读源码文本断言；**一律先剔注释**
    /// （`SourceLockKit.StripComments`）——本片源码注释里恰好写了反例字样（`as DdChargedSwords`、
    /// `_v2Ctx`），不剔注释的锁会被自己的说明文字喂饱。
    /// </summary>
    public sealed class ChannelRangeIndicatorLockTests
    {
        // ============================================================================================
        // ① 基类访问器（G43 范式，禁子类 as）
        // ============================================================================================

        [Fact]
        public void BaseClass_ExposesOnlyReadAccessors()
        {
            string baseClass = ClassBody(Projectiles(), "public abstract class DdChannelBase : MonoBehaviour");

            Assert.Contains("public virtual RangeGeometry ChannelGeometry", baseClass);
            Assert.Contains("public virtual float ChannelProgress01", baseClass);
            Assert.Contains("public virtual bool TryGetChannelAimPoint(out Vector3 aimPoint)", baseClass);
            Assert.Contains("public bool ChannelFinished", baseClass);

            // 默认几何必须 IsValid=false（无 ctx 的兜底路径不画假形状）：基类 getter 只回共享退化快照
            string geo = BracedBlock(baseClass, "public virtual RangeGeometry ChannelGeometry", "基类几何属性体");
            Assert.Contains("NoChannelGeometry", geo);
            Assert.DoesNotContain("RadiusMultiplier", geo);   // 基类不做任何尺寸换算
        }

        [Fact]
        public void EachSubclassMakesAnExplicitGeometryDecision()
        {
            // 三子类都必须显式写 ChannelGeometry（存在性锁）——「默默继承不画」是漏接还是有意，
            // 必须由作者在代码里表态（DdWhirlwindChannel 的有意决定就是回基类退化快照）。
            Assert.Contains("public override RangeGeometry ChannelGeometry",
                ClassBody(Projectiles(), "public class DdChargedSwords : DdChannelBase"));
            Assert.Contains("public override RangeGeometry ChannelGeometry",
                ClassBody(Projectiles(), "public class DdWhirlwindChannel : DdChannelBase"));
            Assert.Contains("public override RangeGeometry ChannelGeometry", Primitive());

            // 斧刃风暴那条旧兜底路径：显式回基类（IsValid=false），且不自己编 5.5m 假圈
            string whirlGeo = BracedBlock(ClassBody(Projectiles(), "public class DdWhirlwindChannel : DdChannelBase"),
                "public override RangeGeometry ChannelGeometry", "斧刃风暴几何属性体");
            Assert.Contains("base.ChannelGeometry", whirlGeo);
            Assert.DoesNotContain("5.5f", whirlGeo);
        }

        [Fact]
        public void PrimitiveChannel_GeometryComesFromPlanAndRadiusMultiplier()
        {
            string primGeo = BracedBlock(Primitive(), "public override RangeGeometry ChannelGeometry", "原语几何属性体");
            Assert.Contains("_ctx.Plan.Targeting", primGeo);
            Assert.Contains("_ctx.RadiusMultiplier", primGeo);
            Assert.Contains("RangeGeometryRules.Build(", primGeo);

            // 秒数态进度不覆写 = 吃基类单源（elapsed / ChannelMaxDuration），不另写一份除法
            Assert.DoesNotContain("override float ChannelProgress01", Primitive());
        }

        [Fact]
        public void ChargedSwords_ProgressIsCountBased()
        {
            string swords = ClassBody(Projectiles(), "public class DdChargedSwords : DdChannelBase");
            string progress = BracedBlock(swords, "public override float ChannelProgress01", "万剑归宗进度属性体");
            Assert.Contains("ChannelRangeRules.ProgressFromCount(swords.Count, _maxWeapons)", progress);
        }

        // ============================================================================================
        // ② 死读陷阱防线（W2b-1 闸门 B-1 同款）：禁 _v2Ctx + 专用快照存在性
        // ============================================================================================

        [Fact]
        public void ChargedSwords_SnapshotsPlanAndMulInInitFromContext()
        {
            string swords = ClassBody(Projectiles(), "public class DdChargedSwords : DdChannelBase");

            // 字段存在（专用快照二键，与 drain 三键同址）
            Assert.Contains("private TargetingPlan _channelPlan;", swords);
            Assert.Contains("private float _channelRadiusMul = 1f;", swords);

            // 赋值必须在 InitFromContext 里、且来源是形参 ctx（不是 _v2Ctx）
            string fromCtx = SourceLockKit.ExtractMethodBody(Projectiles(), "public void InitFromContext(SkillExecutionContext ctx)");
            Assert.Contains("_channelPlan = ctx.Plan.Targeting;", fromCtx);
            Assert.Contains("_channelRadiusMul = ctx.RadiusMultiplier;", fromCtx);
            Assert.DoesNotContain("_v2Ctx.Plan", fromCtx);   // 快照不许挂回死路径

            // Init()（旧链路也走）回中性 ⇒ 旧兜底路径 IsValid=false 不画
            string init = SourceLockKit.ExtractMethodBody(swords, "public override void Init(SoulState soul, Player player, LearnedSkill skill)");
            Assert.Contains("_channelPlan = null;", init);
        }

        [Fact]
        public void GeometryAndProgressPaths_NeverReadDeadV2Ctx()
        {
            string swords = ClassBody(Projectiles(), "public class DdChargedSwords : DdChannelBase");
            string[] paths =
            {
                BracedBlock(swords, "public override RangeGeometry ChannelGeometry", "万剑归宗几何属性体"),
                BracedBlock(swords, "public override float ChannelProgress01", "万剑归宗进度属性体"),
                BracedBlock(swords, "public override bool TryGetChannelAimPoint(out Vector3 aimPoint)", "万剑归宗落点属性体"),
                BracedBlock(Primitive(), "public override RangeGeometry ChannelGeometry", "原语几何属性体"),
                Indicator(),
            };
            foreach (string path in paths)
            {
                // _v2Ctx 在 DdChargedSwords 生产路径恒 null（Init() 清空，裁决 91d2da28）：
                // 几何/进度/落点任何一处读它都是「指示器永不显示」的静默失效。
                Assert.DoesNotContain("_v2Ctx", path);
            }

            // 强制分歧：证明剔注释后靶面仍含真代码（否则上面的 DoesNotContain 可能因为靶面为空而假绿）
            Assert.Contains("RangeGeometryRules.Build(", paths[0]);
            Assert.Contains("ChannelRangeRules.ProgressFromCount(", paths[1]);
        }

        // ============================================================================================
        // ③ 禁子类 as（G43 教训）
        // ============================================================================================

        [Fact]
        public void NewPaths_DoNotDowncastChannelSubclasses()
        {
            string swords = ClassBody(Projectiles(), "public class DdChargedSwords : DdChannelBase");
            string[] paths =
            {
                BracedBlock(swords, "public override RangeGeometry ChannelGeometry", "万剑归宗几何属性体"),
                BracedBlock(swords, "public override float ChannelProgress01", "万剑归宗进度属性体"),
                BracedBlock(swords, "public override bool TryGetChannelAimPoint(out Vector3 aimPoint)", "万剑归宗落点属性体"),
                BracedBlock(Primitive(), "public override RangeGeometry ChannelGeometry", "原语几何属性体"),
                Indicator(),
            };
            foreach (string path in paths)
            {
                Assert.DoesNotContain(" as DdChargedSwords", path);
                Assert.DoesNotContain(" as DdWhirlwindChannel", path);
                Assert.DoesNotContain(" as DdPrimitiveChannel", path);
            }

            // 强制分歧：同一段源码里确实存在「访问器调用」真代码（不是空壳靶面）
            Assert.Contains("ChannelProgress01", Indicator());
        }

        // ============================================================================================
        // ④ 生命周期（子节点继承 / 无独立 TTL / 双材质释放 / 宿主结束后立刻隐）
        // ============================================================================================

        [Fact]
        public void Indicator_IsSpawnedAsChildOfChannelGameObject()
        {
            // [规格同步 · D14/Slice 4b] Spawn 签名加 outerColor（外圈魂环年份色）+ element（圆法阵元素单源），
            // 锚点同步改；本锁断言（子节点/无 DDOL/无脱离）逐字不变，非放宽。
            string spawn = SourceLockKit.ExtractMethodBody(Indicator(),
                "public static DdChannelRangeIndicator Spawn(DdChannelBase host, Color color, Color outerColor, string element)");
            Assert.Contains("go.transform.SetParent(host.transform, false)", spawn);
            Assert.Contains("new GameObject(\"dd_channel_range\")", spawn);
            // 不自建独立根：不许脱离宿主做 DDOL 之类的全局根
            Assert.DoesNotContain("DontDestroyOnLoad", spawn);
            Assert.DoesNotContain("SetParent(null", spawn);
        }

        [Fact]
        public void Indicator_HasNoIndependentTtl()
        {
            string indicator = Indicator();
            Assert.DoesNotContain("expireAt", indicator);
            Assert.DoesNotContain("Destroy(gameObject", indicator);   // 没有「到点自毁」
            Assert.DoesNotContain("Invoke(", indicator);              // 没有延时排程
            Assert.DoesNotContain("Coroutine", indicator);

            // 隐藏靠宿主结束态（跨块状态断言联动：Release/Cancel/打断当帧 s_finished=true）
            string update = SourceLockKit.ExtractMethodBody(indicator, "void Update()");
            Assert.Contains("_host.ChannelFinished", update);
            Assert.Contains("SetShown(false)", update);
        }

        [Fact]
        public void Indicator_ReleasesBothInstanceMaterials()
        {
            // [规格同步 · Slice 6] 圆引导外圈改魂环地面窄槽花纹环带（新增 _outerBandMat 实例材质）
            // ⇒ 实例材质 2 → 3 份，OnDestroy 逐一 Destroy；旧两份断言逐字保留，非放宽。
            string onDestroy = SourceLockKit.ExtractMethodBody(Indicator(), "void OnDestroy()");
            Assert.Contains("Destroy(_outerMat)", onDestroy);
            Assert.Contains("Destroy(_innerMat)", onDestroy);
            Assert.Contains("Destroy(_outerBandMat)", onDestroy);
            Assert.Equal(3, CountOf(onDestroy, "Destroy("));
            // 强制分歧：三处 Destroy 各管各的材质（不是同一句被数多遍）
            Assert.True(onDestroy.IndexOf("Destroy(_outerMat)", StringComparison.Ordinal)
                        != onDestroy.IndexOf("Destroy(_innerMat)", StringComparison.Ordinal));
            Assert.True(onDestroy.IndexOf("Destroy(_outerBandMat)", StringComparison.Ordinal)
                        != onDestroy.IndexOf("Destroy(_outerMat)", StringComparison.Ordinal));
        }

        [Fact]
        public void Indicator_GetsMaterialsFromProcAssetsOnly()
        {
            // [Slice 6 注释同步] 本测试名保留历史意图（原「只许 ProcAssets 现成网格 + 材质」）；
            // Slice 6 起圆外圈环带改消费 SoulRingVisual 共享单位圆盘 + GetOrCreateGroundBodyTexture + body 工厂
            // （CreateTintedDiscMaterial，属规格豁免）；此处 2×GetRangeWireMaterial 仍钉保留给 Cone/Line 的旧外线框材质
            // 与内圈材质，禁令负锁（无 CreatePrimitive / new Mesh / MeshCollider）仍适用。
            // [规格同步 · D14/Slice 4b] Spawn 签名加 outerColor + element（锚点同批同步；材质计数与负向锁原样）。
            string spawn = SourceLockKit.ExtractMethodBody(Indicator(),
                "public static DdChannelRangeIndicator Spawn(DdChannelBase host, Color color, Color outerColor, string element)");
            // **G2 端内回归随动（2026-12-04，尘拍板「A 先修隐形」）**：外层/内层两份实例材质由
            // ProcAssets.GetGlowMaterial 改为 ProcAssets.GetRangeWireMaterial（UV 无关线框材质）。
            // 理由：本仓运行环境里 Shader.Find("Particles/Standard Unlit") 被剥离，GetGlowMaterial 落到
            // 「克隆原版粒子材质」分支（带 _MainTex 贴图）；而程序化网格里只有 CreateTorus 写 UV，
            // 无 UV 网格会整车采到透明纹素 ⇒ 整件不可见。引导指示器在端内同样被报不可见（regA 段 2），
            // 故与本轮 G2 linger/预览修复同口径换材质；计数 2 → 2（只换名字，不换数量）。
            Assert.Equal(2, CountOf(spawn, "ProcAssets.GetRangeWireMaterial("));
            // 负向锁：禁回退到带贴图的 GetGlowMaterial（回退即复发「看不见」）
            Assert.DoesNotContain("ProcAssets.GetGlowMaterial(", spawn);
            // 禁令边界（豁免区只许 ProcAssets 现成网格 + Slice 6 圆外圈环带 SoulRingVisual 共享盘）：不许自拼几何/自造网络实体
            string indicator = Indicator();
            Assert.DoesNotContain("CreatePrimitive", indicator);
            Assert.DoesNotContain("new Mesh(", indicator);
            Assert.DoesNotContain("new Mesh()", indicator);
            Assert.DoesNotContain("MeshCollider", indicator);
        }

        // ============================================================================================
        // ⑤ 双层语义：外层恒真（禁 progress / 禁钳制 / 禁再乘 mul）+ 内层消费 progress
        // ============================================================================================

        [Fact]
        public void OuterRing_AssignmentChainHasNoProgressFactor()
        {
            string outer = SourceLockKit.ExtractMethodBody(Indicator(), "private void ApplyOuter(");
            Assert.DoesNotContain("progress", outer.ToLowerInvariant());
            Assert.DoesNotContain("ChannelProgress01", outer);
            Assert.DoesNotContain("*=", outer);   // m18 X5 教训：复合赋值同样算「乘了 progress」

            // 外圈尺寸直接吃 G1 快照字段（已含 mul），禁二次换算、禁钳制
            Assert.Contains("shape.Radius", outer);
            Assert.Contains("shape.Length", outer);
            Assert.Contains("shape.Width", outer);
            Assert.DoesNotContain("Mathf.Clamp", outer);
        }

        [Fact]
        public void InnerRing_ConsumesProgress01()
        {
            string inner = SourceLockKit.ExtractMethodBody(Indicator(), "private void ApplyInner(");
            Assert.Contains("progress01", inner);
            Assert.Contains("ChannelRangeRules.Clamp01(progress01)", inner);   // 钳制单源
            Assert.True(CountOf(inner, "* k") >= 3, "内圈的圆/扇/线三形态都必须乘同一进度因子 k");

            // 强制分歧：外圈那侧没有 progress 因子（若两处都有，本片就退化成「两层一起涨」的假双层）
            string outer = SourceLockKit.ExtractMethodBody(Indicator(), "private void ApplyOuter(");
            Assert.DoesNotContain("progress01", outer);
        }

        [Fact]
        public void NoCompoundMultiplyByProgressAnywhere()
        {
            string indicator = Indicator();
            string[] lines = indicator.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].IndexOf("*=", StringComparison.Ordinal) < 0) continue;
                Assert.DoesNotContain("progress", lines[i].ToLowerInvariant());
                Assert.DoesNotContain("Progress01", lines[i]);
            }
        }

        [Fact]
        public void Indicator_NeverMultipliesByRadiusMultiplierTwice()
        {
            // 几何已含 mul（RangeGeometryRules.Build 内部已乘）：渲染侧再乘一次 = 尺寸假大一倍
            Assert.DoesNotContain("RadiusMultiplier", Indicator());
        }

        // ============================================================================================
        // ⑥ 落点同源（万剑归宗：外圈圆心 = 每帧 AimPoint，与 OnRelease 齐射同一调用）
        // ============================================================================================

        [Fact]
        public void AimPoint_IsPairedBetweenReleaseAndChannelAccessor()
        {
            string sp = Projectiles();
            Assert.Equal(2, CountOf(sp, "SkillProjectiles.AimPoint("));

            string swords = ClassBody(sp, "public class DdChargedSwords : DdChannelBase");
            string accessor = BracedBlock(swords, "public override bool TryGetChannelAimPoint(out Vector3 aimPoint)", "万剑归宗落点属性体");
            string release = SourceLockKit.ExtractMethodBody(swords, "protected override void OnRelease()");

            Assert.Contains("SkillProjectiles.AimPoint(player)", accessor);
            Assert.Contains("SkillProjectiles.AimPoint(player)", release);
        }

        [Fact]
        public void OuterCircle_HonorsAimAnchorEachFrame()
        {
            string indicator = Indicator();
            string center = SourceLockKit.ExtractMethodBody(indicator, "private static Vector3 CircleCenter(");
            Assert.Contains("AimAnchorKind.AimPoint", center);
            Assert.Contains("hasAim", center);   // 拿不到准星点时退回自身锚点，不画到世界原点

            string update = SourceLockKit.ExtractMethodBody(indicator, "void Update()");
            Assert.Contains("_host.TryGetChannelAimPoint(out aimPoint)", update);   // 每帧现取（不是施放瞬间快照）

            string outer = SourceLockKit.ExtractMethodBody(indicator, "private void ApplyOuter(");
            Assert.Contains("CircleCenter(shape.Anchor", outer);
        }

        // ============================================================================================
        // ⑦ 挂接点（两个 ctx 入口接、旧兜底不接）
        // ============================================================================================

        [Fact]
        public void BothContextEntryPoints_SpawnTheIndicator()
        {
            string sp = Projectiles();
            string prim = SourceLockKit.ExtractMethodBody(sp, "public static void BeginPrimitiveChannel(SkillExecutionContext ctx)");
            string swords = SourceLockKit.ExtractMethodBody(sp, "public static void BeginChargedSwordsFromContext(SkillExecutionContext ctx)");
            Assert.Contains("DdChannelRangeIndicator.Spawn(comp", prim);
            Assert.Contains("DdChannelRangeIndicator.Spawn(c", swords);
            // 颜色走既有表现色单源（与宿主脉冲环同色），不另取一份
            Assert.Contains("SoulSkillFx.ResolvePresentationColor(ctx)", prim);
            Assert.Contains("SoulSkillFx.ResolvePresentationColor(ctx)", swords);
        }

        [Fact]
        public void LegacyBeginChannel_DoesNotSpawnTheIndicator()
        {
            string legacy = SourceLockKit.ExtractMethodBody(Projectiles(),
                "public static void BeginChannel(SoulState soul, Player player, LearnedSkill skill)");
            Assert.DoesNotContain("DdChannelRangeIndicator", legacy);
            // 该路径的几何恒 IsValid=false（无 plan）：不挂指示器是**有意**的，不是漏接
            Assert.Contains("DdWhirlwindChannel", legacy);
        }

        [Fact]
        public void PulseVisualRemoved_AndDrainChainUntouched()
        {
            string prim = Primitive();
            // [规格同步 · 尘拍板 删旧脉冲冲击波] 引导每脉冲膨胀环 + 释放结束环已删（由旋转法阵+外圈环带取代）
            Assert.DoesNotContain("DdNovaRing", prim);
            // drain 链零触碰（W2b-1 刚合入）：两处 Evaluate 各仍 1 次，本片一行未动
            Assert.Equal(1, CountOf(prim, "SkillChannelCurveRules.Evaluate("));
            Assert.Equal(1, CountOf(Projectiles(), "SkillChannelCurveRules.Evaluate("));
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        /// <summary>`src/SkillProjectiles.cs`（剔注释、统一 LF）。</summary>
        private static string Projectiles()
        {
            return Code("src", "SkillProjectiles.cs");
        }

        /// <summary>`src/DdPrimitiveChannel.cs`（剔注释、统一 LF）。</summary>
        private static string Primitive()
        {
            return Code("src", "DdPrimitiveChannel.cs");
        }

        /// <summary>`src/ChannelRangeVfx.cs`（剔注释、统一 LF）。</summary>
        private static string Indicator()
        {
            return Code("src", "ChannelRangeVfx.cs");
        }

        private static string Code(params string[] parts)
        {
            return SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts)), Encoding.UTF8)
                .Replace("\r\n", "\n"));
        }

        /// <summary>取类体（含首尾花括号；配平走 SourceLockKit，注释/字面量里的花括号不参与）。</summary>
        private static string ClassBody(string source, string classHeader)
        {
            return SourceLockKit.ExtractBracedBlockAfter(source, classHeader, "类体");
        }

        /// <summary>取属性/方法体（锚点之后的第一个代码花括号块）。</summary>
        private static string BracedBlock(string source, string anchor, string label)
        {
            return SourceLockKit.ExtractBracedBlockAfter(source, anchor, label);
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int i = 0;
            while (true)
            {
                int at = text.IndexOf(needle, i, StringComparison.Ordinal);
                if (at < 0) return n;
                n++;
                i = at + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
