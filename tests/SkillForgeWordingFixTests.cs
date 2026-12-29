using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-R1e 文案单：C17 冷却自动描述讲反 / C39 pierce 标签错位 / C40 残余硬编码文案。
    /// 三条都是**用户可见文案**缺陷，故这里的断言全部盯在「玩家看到的字」上：
    /// set 档必须说「设为」（旧 bug 说的是「减少」，反断言锁住不许回潮）、pierce 必须说「穿透」而不是「穿透数」。
    /// 口径真源：docs/参数契约.md §8.3（cd_op 三档：set=绝对值设定 / reset=清空立即可用 / add=剩余±值）。
    /// </summary>
    public sealed class SkillForgeWordingFixTests
    {
        // ============================================================================================
        // C17：set_cooldown_or_flag 自动描述（讲结果，不讲反）
        // ============================================================================================

        private static SkillDefV3 CooldownDef(string flag, string cooldown = null, string cdOp = null, string value = null)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag };
            if (flag != null) p.Params["flag"] = flag;
            if (cooldown != null) p.Params["cooldown"] = cooldown;
            if (cdOp != null) p.Params["cd_op"] = cdOp;
            if (value != null) p.Params["value"] = value;
            def.Payloads.Add(p);
            return def;
        }

        [Fact]
        public void SetCooldown_SetCd_DescribesAbsoluteSet_AndNeverSaysReduce()
        {
            // 旧 bug 原文：「冷却时间减少 10 秒」。实际语义：SoulState.SetCooldown(slot, 10) 写 Time.time + 10，
            // 是**绝对值设定**，不是从当前剩余里减 10 秒。反断言防止回潮。
            string desc = SkillForgeDescription.Generate(CooldownDef("set_cd", "10"));
            Assert.Contains("冷却时间设为 10 秒", desc);
            Assert.DoesNotContain("减少", desc);
        }

        [Theory]
        [InlineData("override_cd")]
        [InlineData("cooldown")]
        public void SetCooldown_FlagAliases_AlsoDescribeAbsoluteSet(string flag)
        {
            // SkillPayloadExecutor.ExecuteSetCooldownOrFlag 把这三个字面量归并成同一档（isSet）
            string desc = SkillForgeDescription.Generate(CooldownDef(flag, "12.5"));
            Assert.Contains("冷却时间设为 12.5 秒", desc);
            Assert.DoesNotContain("减少", desc);
        }

        [Fact]
        public void SetCooldown_ResetCd_DescribesImmediatelyAvailable()
        {
            string desc = SkillForgeDescription.Generate(CooldownDef("reset_cd"));
            Assert.Contains("冷却立即结束", desc);
            Assert.DoesNotContain("减少", desc);
        }

        [Fact]
        public void SetCooldown_CdOpAdd_DescribesRemainingShiftBySign()
        {
            // add 档是唯一在「当前剩余」上加减的档，增减量读 value（不是 cooldown）
            string up = SkillForgeDescription.Generate(CooldownDef("set_cd", "10", "add", "5"));
            Assert.Contains("冷却剩余增加 5 秒", up);

            string down = SkillForgeDescription.Generate(CooldownDef("set_cd", "10", "add", "-3"));
            Assert.Contains("冷却剩余减少 3 秒", down);
            Assert.DoesNotContain("冷却时间设为", down);
        }

        [Fact]
        public void SetCooldown_ExplicitCdOp_WinsOverFlagDefault()
        {
            // 显式 cd_op 优先 —— 这是**描述层口径**：运行时只在跨技路径（cd_scope≠self）才让显式 op 覆盖 flag
            // 推出的一档（ApplyCrossSkillCooldown），自作用域只认 flag 不读 cd_op。该分歧见 G1 记债
            // （归 G37 / cd_scope 单）；cd_op 全仓 csv/cfg 零命中 ⇒ 零玩家影响。断言仍锁描述层行为，方向不改。
            string desc = SkillForgeDescription.Generate(CooldownDef("set_cd", "10", "reset"));
            Assert.Contains("冷却立即结束", desc);
            Assert.DoesNotContain("设为", desc);
        }

        [Fact]
        public void SetCooldown_NonCooldownFlag_EchoesFreeFormMark()
        {
            // flag 是自由符号：非冷却字面量仍原样回显（不吞信息、不硬塞冷却语义）
            string desc = SkillForgeDescription.Generate(CooldownDef("my_custom_switch"));
            Assert.Contains("设置标记「my_custom_switch」", desc);
            Assert.DoesNotContain("冷却时间设为", desc);
        }

        // ============================================================================================
        // C39：pierce 是 0/1 开关，不是次数
        // ============================================================================================

        [Fact]
        public void FieldLabels_Pierce_IsSwitchNotCount()
        {
            Assert.Equal("穿透", SkillForgeFieldLabels.ParamKey("pierce"));
            Assert.DoesNotContain("数", SkillForgeFieldLabels.ParamKey("pierce"));
        }

        [Fact]
        public void FieldLabels_PierceHint_StatesZeroOneDomain()
        {
            // 占位提示报取值域：0/1，避免被当成「穿透次数」填数字
            Assert.Contains("0/1", SkillForgeFieldLabels.ParamRangeHint("pierce"));
        }

        [Fact]
        public void FieldLabels_PierceValueTable_StillDistinctFromKeyLabel()
        {
            // pierce 同时也是一种伤害类型与一种弹道预设：标签表与值表是两张表，别混改
            Assert.Equal("穿刺", SkillForgeFieldLabels.DamageType("pierce"));
            Assert.Equal("穿透", SkillForgeFieldLabels.ProjectilePattern("pierce"));
        }

        // ============================================================================================
        // C40 残余：持续域 drain 失败文案走 L.T 单源（SkillPrimitiveComponents 不在 Core 工程，
        // 无法在 xUnit 里调用运行时代码，故按仓库既有范式做源码级扫描锁）
        // ============================================================================================

        [Fact]
        public void PersistentZone_DrainFail_UsesLocalizedKey_NotHardcodedChinese()
        {
            string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillPrimitiveComponents.cs"));
            // R1e-r2：“蓄力”措辞在持续域/陷阱场景误导（那里没有蓄力），故改专用键
            Assert.Contains("L.T(\"custom_spirit_exhausted\")", src);
            Assert.DoesNotContain("custom_charge_nospirit", src);
            Assert.DoesNotContain("魂力耗尽", src);
        }

        [Fact]
        public void PersistentZone_DrainFail_KeepsDisplayNamePrefix()
        {
            // 前缀拼接仍在调用点保留（键文本不带占位符、不带前缀），故 L.T 直接单参调用
            string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillPrimitiveComponents.cs"));
            Assert.Contains("_ctx.DisplayName + \"：\" + L.T(\"custom_spirit_exhausted\")", src);
        }

        [Fact]
        public void SpiritExhaustedKey_IsDefined_InLocalizationSingleSource()
        {
            string loc = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "Localization.cs"));
            Assert.Contains("\"custom_spirit_exhausted\"", loc);
            Assert.Contains("魂力耗尽，效果中断", loc);
            // 蓄力键保留不动（蓄力/引导路径仍在用）
            Assert.Contains("\"custom_charge_nospirit\"", loc);
            Assert.Contains("魂力不足，无法继续蓄力", loc);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
