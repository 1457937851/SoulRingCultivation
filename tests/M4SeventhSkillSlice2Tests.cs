using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M4 工单 08 切片 2：第七魂技固化真身的施放分流判定与 <see cref="SkillCatalog.Resolve"/> 真身短路。
    /// 覆盖：slot7+truebody 才走真身分支（Cast 分流 / HUD 真身态共用判定）、
    ///       真身条目 Resolve 短路为 fallback 而绝不误解析成该武魂 CsvSlot7 普通技能。
    /// </summary>
    // M8-17：MaxRings 参数化测试会短暂改写 SkillSlotRules.ConfiguredMaxSlots 静态注入点，
    // 本类（读 MaxSlots 的槽位行为）同放 StaticRuntimeState collection 串行，杜绝跨类并行读到注入残留的假红窗口。
    [Collection("StaticRuntimeState")]
    public sealed class M4SeventhSkillSlice2Tests
    {
        // ---------- IsTrueBodySlot：Cast 分流 + HUD 真身态共用的纯判定 ----------

        [Fact]
        public void IsTrueBodySlot_OnlySlotSevenTrueBody()
        {
            Assert.True(SkillSlotRules.IsTrueBodySlot(7, "truebody"));
            Assert.False(SkillSlotRules.IsTrueBodySlot(7, "active"), "slot7 普通主动不误判为真身");
            Assert.False(SkillSlotRules.IsTrueBodySlot(7, "passive"), "slot7 普通被动不误判为真身（被动提示不误伤）");
            Assert.False(SkillSlotRules.IsTrueBodySlot(8, "truebody"), "非 slot7 的真身类型不认（异常数据走普通分支）");
            Assert.False(SkillSlotRules.IsTrueBodySlot(1, "truebody"));
            Assert.False(SkillSlotRules.IsTrueBodySlot(7, null));
            Assert.False(SkillSlotRules.IsTrueBodySlot(7, ""));
            Assert.False(SkillSlotRules.IsTrueBodySlot(7, "TrueBody"), "Type 用 Ordinal 严判，大小写不误认");
        }

        // ---------- Resolve 真身短路 ----------

        [Fact]
        public void Resolve_TrueBody_ShortCircuitsToFallback_InsteadOfSlotSevenSkill()
        {
            // 构造一个 CsvSlot=7 的普通主动技能：若真身不短路，会因「按槽位放宽匹配」被误解析成它。
            var active = new ActiveSkillRowV2
            {
                SkillId = "W01_A07",
                WuhunId = "W01",
                Slot = 7,
                School = "强攻",
                NameBase = "第七魂技",
                DisplayDesc = "本应只属于普通技能池。",
                Cd = 30f,
                SpiritCost = 40f,
                DmgScale = 2.0f
            };
            var catalog = SkillCatalog.CreateFromV2Rows(
                new[] { active }, null, null);

            // 对照：普通 slot7 记录仍能命中 CsvSlot7 技能（证明目录里确有该技能，短路是必要防线）。
            var normal = catalog.Resolve(new SkillRefRecord
            {
                WuhunId = "W01",
                SkillId = "W01_A07",
                Type = "active",
                Slot = 7,
                Order = 7
            });
            Assert.False(normal.IsFallback);
            Assert.Equal("第七魂技", normal.Name);
            Assert.Equal(30f, normal.Cd, 3);

            // 真身条目：短路返回 fallback，Name/SkillId/Type 原样透传，绝不拿到「第七魂技」的 Cd/耗魂/名字。
            var tb = catalog.Resolve(SkillSlotRules.NewTrueBodyRecord("W01"));
            Assert.True(tb.IsFallback);
            Assert.Equal("武魂真身", tb.Name);
            Assert.Equal("truebody", tb.SkillId);
            Assert.Equal("truebody", tb.Type);
            Assert.Equal(SkillSlotRules.TrueBodySlot, tb.Slot);
            Assert.Equal(SkillCatalog.FallbackCd, tb.Cd, 3);
            Assert.Equal(SkillCatalog.FallbackSpirit, tb.Spirit, 3);
            Assert.Equal("", tb.EffectText);
            Assert.Equal("", tb.DisplayDesc);
        }
    }
}
