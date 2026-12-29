using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 需求 truebody-v1 §A2「真身期换/拔/收武器不露浮空武器」的离线单测：
    /// 「扫不扫 / 扫到的东西要不要追加进隐藏账本 / 死引用要不要丢」三件事的唯一真源
    /// = TrueBodyVisualLedgerRules（零 Unity 依赖），宿主 BeastMorph/SkillSystem 只执行。
    /// </summary>
    public sealed class TrueBodyVisualLedgerRulesTests
    {
        [Theory]
        [InlineData(BodyVisualRendererKind.SkinnedMesh, true)]
        [InlineData(BodyVisualRendererKind.Mesh, true)]
        [InlineData(BodyVisualRendererKind.Particle, false)]
        [InlineData(BodyVisualRendererKind.Line, false)]
        [InlineData(BodyVisualRendererKind.Trail, false)]
        [InlineData(BodyVisualRendererKind.Sprite, false)]
        [InlineData(BodyVisualRendererKind.Unknown, false)]
        public void IsPresentationKind_OnlyBodyAndEquipmentMeshes(BodyVisualRendererKind kind, bool expected)
        {
            Assert.Equal(expected, TrueBodyVisualLedgerRules.IsPresentationKind(kind));
        }

        [Theory]
        // 新出现的展示层网格（换/拔武器时的 MeshRenderer）⇒ 当场关掉并登记（本单主修缺陷）
        [InlineData(BodyVisualRendererKind.Mesh, true, false, VisualLedgerAction.Append)]
        [InlineData(BodyVisualRendererKind.SkinnedMesh, true, false, VisualLedgerAction.Append)]
        // 已在账本又被外部点亮 ⇒ 再关一次但不重复登记（防账本膨胀）
        [InlineData(BodyVisualRendererKind.Mesh, true, true, VisualLedgerAction.Reapply)]
        [InlineData(BodyVisualRendererKind.SkinnedMesh, true, true, VisualLedgerAction.Reapply)]
        // 当前关着 ⇒ 一律不碰（账本语义 = 只记「我们关掉的、关之前是亮的」）
        [InlineData(BodyVisualRendererKind.Mesh, false, false, VisualLedgerAction.SkipNotEnabled)]
        [InlineData(BodyVisualRendererKind.Mesh, false, true, VisualLedgerAction.SkipNotEnabled)]
        // 特效类 ⇒ 永不入账（退出时强行点亮会把已收尾的特效复活成定格）
        [InlineData(BodyVisualRendererKind.Particle, true, false, VisualLedgerAction.SkipNotPresentation)]
        [InlineData(BodyVisualRendererKind.Trail, true, false, VisualLedgerAction.SkipNotPresentation)]
        [InlineData(BodyVisualRendererKind.Line, true, true, VisualLedgerAction.SkipNotPresentation)]
        [InlineData(BodyVisualRendererKind.Sprite, true, false, VisualLedgerAction.SkipNotPresentation)]
        [InlineData(BodyVisualRendererKind.Unknown, true, false, VisualLedgerAction.SkipNotPresentation)]
        public void Decide_DecisionTable(BodyVisualRendererKind kind, bool enabled, bool tracked, VisualLedgerAction expected)
        {
            Assert.Equal(expected, TrueBodyVisualLedgerRules.Decide(kind, enabled, tracked));
        }

        [Fact]
        public void Decide_NeverAppendsDisabledOrEffectRenderer()
        {
            // 全组合不变量（防后人改判定顺序时把「关着的」或「特效」追加进账本 —— 那会让退出恢复越权点亮）
            foreach (BodyVisualRendererKind kind in Enum.GetValues(typeof(BodyVisualRendererKind)))
            {
                foreach (bool enabled in new[] { true, false })
                {
                    foreach (bool tracked in new[] { true, false })
                    {
                        var action = TrueBodyVisualLedgerRules.Decide(kind, enabled, tracked);
                        if (!enabled) Assert.NotEqual(VisualLedgerAction.Append, action);
                        if (!TrueBodyVisualLedgerRules.IsPresentationKind(kind))
                            Assert.NotEqual(VisualLedgerAction.Append, action);
                        if (tracked) Assert.NotEqual(VisualLedgerAction.Append, action);
                    }
                }
            }
        }

        [Fact]
        public void ShouldScan_FirstScanOrElapsedInterval()
        {
            const float interval = TrueBodyVisualLedgerRules.ScanIntervalSeconds;
            // 从未扫过（0）⇒ 立刻扫
            Assert.True(TrueBodyVisualLedgerRules.ShouldScan(10f, 0f, interval));
            // 刚好到点 ⇒ 扫（>= 而非 >，否则每轮会多跳一帧）
            Assert.True(TrueBodyVisualLedgerRules.ShouldScan(10f, 10f - interval, interval));
            // 没到点 ⇒ 不扫（这就是「不每帧全量扫」的落点）
            Assert.False(TrueBodyVisualLedgerRules.ShouldScan(10f, 10f - interval * 0.5f, interval));
        }

        [Fact]
        public void ShouldScan_DegenerateClockStillScans()
        {
            const float interval = 0.1f;
            // 换世界 / 读档后 Time.time 可能回拨：宁可多扫一次也绝不漏扫（漏扫 = 隐形身体旁一直浮着剑）
            Assert.True(TrueBodyVisualLedgerRules.ShouldScan(5f, 100f, interval));
            Assert.True(TrueBodyVisualLedgerRules.ShouldScan(float.NaN, 1f, interval));
            Assert.True(TrueBodyVisualLedgerRules.ShouldScan(1f, float.NaN, interval));
            // 间隔非正（配置/误传）⇒ 视为不节流
            Assert.True(TrueBodyVisualLedgerRules.ShouldScan(10f, 9.999f, 0f));
            Assert.True(TrueBodyVisualLedgerRules.ShouldScan(10f, 9.999f, -1f));
        }

        [Fact]
        public void ScanInterval_IsLowFrequencyButResponsive()
        {
            // 契约：不能是每帧（60fps ≈ 0.0167s），也不能慢到肉眼看出浮空武器
            Assert.Equal(0.1f, TrueBodyVisualLedgerRules.ScanIntervalSeconds, 4);
            Assert.True(TrueBodyVisualLedgerRules.ScanIntervalSeconds >= 0.05f, "太快等于每帧全量扫");
            Assert.True(TrueBodyVisualLedgerRules.ScanIntervalSeconds <= 0.25f, "太慢会看出浮空武器");
        }

        [Fact]
        public void KeepEntry_DropsDestroyedUnityReferences()
        {
            Assert.True(TrueBodyVisualLedgerRules.KeepEntry(true));
            Assert.False(TrueBodyVisualLedgerRules.KeepEntry(false));
        }
    }
}
