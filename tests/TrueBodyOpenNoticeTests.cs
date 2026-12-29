using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// truebody-open-notice（尘 2026-12-23 拍板）：武魂真身开启中央提示「按类别自动全列当前真身全部增益」。
    /// 唯一拼装点 = Core TrueBodyRules.BuildOpenNotice（宿主 SkillSystem 只调它 + ShowMsg）。
    /// 本文件锁什么：
    ///  ① 每个类别（近战/双手/弓/弩/法杖/护甲/盾/兽/Boss/辅助工具/辅助食物）提示整句逐字正确，
    ///     期望值全部由 TrueBodyRules / TrueBodyProjectileRules 常量与规格现推（不写第二份策划数字）；
    ///  ② 不重复列「伤害」（旧 dmgPart + stats 双列的回头路）且段内无重复段；
    ///  ③ 时长读入参（12 秒 / 120.5 秒 / 1 秒）、不写死 25/300；收回手持件尾巴 0 不出、N&gt;0 才出；
    ///  ④ 视觉档词表单源（TrueBodyRules.VisualWordFor，truebody-words-fallcushion）：各类别配词逐项钉死，
    ///     护甲无视觉词（空串，提示无多余逗号/空括号），兽/Boss morph 成功/失败兜底不变；空词/空白词输出干净；
    ///  ⑤ 源码锁：宿主只调走 Core 整句 + Core 配词（不得手写第二份词表/switch，视觉词字面量在宿主绝迹）；
    ///     Core 拼装器现算全部规则入口，且拼装器区段内无白名单外数值字面量。
    /// </summary>
    public sealed class TrueBodyOpenNoticeTests
    {
        private static readonly string[] s_allSoulIds =
        {
            "W01", "W19", "W07", "W08", "W10", "W11", "W18", "W15", "W22", "B05", "S01"
        };

        private static string N(float v) => v.ToString("0.#", CultureInfo.InvariantCulture);
        private static string I(int v) => v.ToString(CultureInfo.InvariantCulture);
        private static string Sec(float seconds) => "（" + N(seconds) + " 秒）";

        private static string CategoryOf(string soulId)
        {
            if (soulId.StartsWith("S", StringComparison.Ordinal)) return "boss";
            if (soulId.StartsWith("B", StringComparison.Ordinal)) return "beast";
            return "weapon";
        }

        // ============================================================================================
        // ① 各器档整句（期望值由 TrueBodyRules / TrueBodyProjectileRules 现推）
        // ============================================================================================

        [Fact]
        public void Melee_ListsDamageAttackSpeedLifestealCrit()
        {
            Assert.Equal("武魂覆刃", TrueBodyRules.VisualWordFor("W01", "weapon", false));
            Assert.Equal("武魂覆刃", TrueBodyRules.VisualWordFor("W19", "weapon", false));
            string expected = "武魂真身！伤害+" + N(TrueBodyRules.BaseDamagePct) + "%"
                + " 攻速+" + N(TrueBodyRules.OffenseAttackSpeedPct) + "%"
                + " 吸血+" + N(TrueBodyRules.OffenseLifestealPct) + "%"
                + " 暴击+" + N(TrueBodyRules.OffenseCritChancePct) + "%"
                + "，武魂覆刃" + Sec(TrueBodyRules.DurationSeconds);
            string msg = TrueBodyRules.BuildOpenNotice("W01", "weapon", TrueBodyRules.DurationSeconds, TrueBodyRules.VisualWordFor("W01", "weapon", false), 0);
            Assert.Equal(expected, msg);
            // 双手档同包（OffenseTwoHanded → MeleeStats）
            Assert.Equal(expected, TrueBodyRules.BuildOpenNotice("W19", "weapon", TrueBodyRules.DurationSeconds, TrueBodyRules.VisualWordFor("W19", "weapon", false), 0));
            // 「伤害+」只列一遍（旧 dmgPart 与 stats 双列 = 重复列「伤害 +60%」的回头路）
            Assert.Equal(1, CountOf(msg, "伤害+"));
        }

        [Theory]
        [InlineData("W07", "武魂附弓")] // 弓
        [InlineData("W08", "武魂附弩")] // 弩
        public void Ranged_ListsDamageReloadProjectileSpec(string soulId, string visualWord)
        {
            Assert.Equal(visualWord, TrueBodyRules.VisualWordFor(soulId, "weapon", false));
            var weapon = TrueBodyRules.WeaponFactorsFor(soulId, "weapon");
            var proj = TrueBodyRules.ProjectileSpecFor(soulId, "weapon");
            Assert.True(proj.HasValue);
            // 各段只在规格真给了强化时出现（弓/弩当前规格：弹速×1.2 + 穿透 4 目标，射程因子 = 1f 不出段）
            string expected = "武魂真身！伤害+" + N(TrueBodyRules.BaseDamagePct) + "%"
                + " 装填-" + N((1f - weapon.ReloadMultiplier) * 100f) + "%"
                + (proj.Value.SpeedMultiplier > 1f ? " 弹速+" + N((proj.Value.SpeedMultiplier - 1f) * 100f) + "%" : "")
                + (proj.Value.TtlMultiplier > 1f ? " 射程+" + N((proj.Value.TtlMultiplier - 1f) * 100f) + "%" : "")
                + " 穿透" + I(proj.Value.PierceTargetCount) + "目标"
                + "，" + visualWord + Sec(TrueBodyRules.DurationSeconds);
            string msg = TrueBodyRules.BuildOpenNotice(soulId, "weapon", TrueBodyRules.DurationSeconds, TrueBodyRules.VisualWordFor(soulId, "weapon", false), 0);
            Assert.Equal(expected, msg);
            Assert.Equal(1, CountOf(msg, "伤害+"));
        }

        [Fact]
        public void Staff_ListsDamageSpiritCostExtraShotRange()
        {
            Assert.Equal("武魂附杖", TrueBodyRules.VisualWordFor("W10", "weapon", false));
            var weapon = TrueBodyRules.WeaponFactorsFor("W10", "weapon");
            var proj = TrueBodyRules.ProjectileSpecFor("W10", "weapon");
            Assert.True(proj.HasValue);
            string expected = "武魂真身！伤害+" + N(TrueBodyRules.BaseDamagePct) + "%"
                + " 魂耗-" + N(TrueBodyRules.StaffSpiritCostPct) + "%"
                + " 弹数+" + I(weapon.ProjectilesExtra)
                + " 射程+" + N((proj.Value.TtlMultiplier - 1f) * 100f) + "%"
                + "，武魂附杖" + Sec(TrueBodyRules.DurationSeconds);
            string msg = TrueBodyRules.BuildOpenNotice("W10", "weapon", TrueBodyRules.DurationSeconds, TrueBodyRules.VisualWordFor("W10", "weapon", false), 0);
            Assert.Equal(expected, msg);
            // 魂耗是「正 pct = 减耗」：只能写「魂耗-50%」，不能反号成 +
            Assert.DoesNotContain("魂耗+", msg);
        }

        [Fact]
        public void Armor_ListsDamageDamageReductionReflect()
        {
            // 护甲没有光 ⇒ 视觉词为空串，提示里不显示视觉词这段（不能留多余逗号/空括号）
            Assert.Equal("", TrueBodyRules.VisualWordFor("W11", "weapon", false));
            string expected = "武魂真身！伤害+" + N(TrueBodyRules.BaseDamagePct) + "%"
                + " 减伤" + N(TrueBodyRules.DefenseDamageTakenPct) + "%"
                + " 反伤+" + N(TrueBodyRules.DefenseReflectPct) + "%"
                + Sec(TrueBodyRules.DurationSeconds);
            string msg = TrueBodyRules.BuildOpenNotice("W11", "weapon", TrueBodyRules.DurationSeconds, TrueBodyRules.VisualWordFor("W11", "weapon", false), 0);
            Assert.Equal(expected, msg);
            // DamageTakenPct 正值为减伤（Core 标签「减伤」），不得误写成「受伤+30%」
            Assert.DoesNotContain("受伤+", msg);
            Assert.DoesNotContain("，", msg);
            Assert.DoesNotContain("武魂覆刃", msg);
            Assert.DoesNotContain("（）", msg);
        }

        [Fact]
        public void Shield_ListsDamageBlockParryWindow()
        {
            var weapon = TrueBodyRules.WeaponFactorsFor("W18", "weapon");
            var parry = TrueBodyRules.ParrySpecFor("W18", "weapon");
            Assert.True(parry.HasValue);
            string expected = "武魂真身！伤害+" + N(TrueBodyRules.BaseDamagePct) + "%"
                + " 格挡+" + N((weapon.BlockPowerMultiplier - 1f) * 100f) + "%"
                + " 盾反窗口+" + N(parry.Value.WindowExtensionSeconds) + "s"
                + " 起手" + I(parry.Value.InitialCharges) + "层"
                + "，武魂覆盾" + Sec(TrueBodyRules.DurationSeconds);
            Assert.Equal("武魂覆盾", TrueBodyRules.VisualWordFor("W18", "weapon", false));
            string msg = TrueBodyRules.BuildOpenNotice("W18", "weapon", TrueBodyRules.DurationSeconds, TrueBodyRules.VisualWordFor("W18", "weapon", false), 0);
            Assert.Equal(expected, msg);
            Assert.Equal(1, CountOf(msg, "伤害+"));
        }

        // ============================================================================================
        // ② 兽/Boss 档
        // ============================================================================================

        [Theory]
        [InlineData("B05", "beast")]
        [InlineData("S01", "boss")]
        public void BeastAndBoss_ListDamageHpMoveKnockbackImmune(string soulId, string category)
        {
            string expected = "武魂真身！伤害+" + N(TrueBodyRules.BaseDamagePct) + "%"
                + " 生命+" + N(TrueBodyRules.BeastMaxHpPct) + "%"
                + " 移速+" + N(TrueBodyRules.BeastMoveSpeedPct) + "%"
                + " 免退"
                + "，化为本体" + Sec(TrueBodyRules.DurationSeconds);
            string msg = TrueBodyRules.BuildOpenNotice(soulId, category, TrueBodyRules.DurationSeconds, TrueBodyRules.VisualWordFor(soulId, category, true), 0);
            Assert.Equal(expected, msg);
            // 兽/Boss 视觉档不变：morph 成功 = 化为本体；morph 失败兜底 = 体型放大
            Assert.Equal("化为本体", TrueBodyRules.VisualWordFor(soulId, category, true));
            Assert.Equal("体型放大", TrueBodyRules.VisualWordFor(soulId, category, false));
            // 免退是布尔语义：只出名字不出数值（"免退+1%" 这类错拼）
            Assert.Contains(" 免退，", msg);
            Assert.DoesNotContain("免退+", msg);
        }

        // ============================================================================================
        // ③ 辅助两档：团队光环各项全列（不再只有「团队增益展开」四个字）
        // ============================================================================================

        [Fact]
        public void SupportTool_ListsFullTeamAura()
        {
            var aura = TrueBodyRules.SupportAuraFor("W15", "weapon");
            Assert.True(aura.HasValue);
            Assert.Equal(0f, aura.Value.StaminaRegen); // 工具型无耐力段
            string expected = "武魂真身！团队光环" + N(aura.Value.Radius) + "m"
                + " 回血+" + N(aura.Value.HpRegen) + "/s"
                + " 回魂+" + N(aura.Value.SpiritRegen) + "/s"
                + " 全抗+" + N(aura.Value.ResAllPct) + "%"
                + "，武魂覆刃" + Sec(TrueBodyRules.DurationSeconds);
            string msg = TrueBodyRules.BuildOpenNotice("W15", "weapon", TrueBodyRules.DurationSeconds, TrueBodyRules.VisualWordFor("W15", "weapon", false), 0);
            Assert.Equal(expected, msg);
            // 类别串写 support 也一样（Classify 按 id 命中 SupportTool）
            Assert.Equal(expected, TrueBodyRules.BuildOpenNotice("W15", "support", TrueBodyRules.DurationSeconds, TrueBodyRules.VisualWordFor("W15", "support", false), 0));
            // 辅助工具沿用「武魂覆刃」
            Assert.Equal("武魂覆刃", TrueBodyRules.VisualWordFor("W15", "weapon", false));
            Assert.Equal("武魂覆刃", TrueBodyRules.VisualWordFor("W15", "support", false));
            // 辅助档零自身增伤（P1）：绝不出现「伤害+」
            Assert.DoesNotContain("伤害+", msg);
            Assert.DoesNotContain("团队增益展开", msg);
        }

        [Fact]
        public void SupportFood_ListsStaminaAuraAndFoodValue()
        {
            var aura = TrueBodyRules.SupportAuraFor("W22", "weapon");
            var food = TrueBodyRules.FoodSpecFor("W22", "weapon");
            Assert.True(aura.HasValue && food.HasValue);
            Assert.Equal(0f, aura.Value.HpRegen); // 食物型无回血段
            string expected = "武魂真身！团队光环" + N(aura.Value.Radius) + "m"
                + " 耐力回复+" + N(aura.Value.StaminaRegen) + "%"
                + " 食物数值+" + N((food.Value.FoodValueMultiplier - 1f) * 100f) + "%"
                + "，武魂覆刃" + Sec(TrueBodyRules.DurationSeconds);
            string msg = TrueBodyRules.BuildOpenNotice("W22", "weapon", TrueBodyRules.DurationSeconds, TrueBodyRules.VisualWordFor("W22", "weapon", false), 0);
            Assert.Equal(expected, msg);
            // 辅助食物沿用「武魂覆刃」
            Assert.Equal("武魂覆刃", TrueBodyRules.VisualWordFor("W22", "weapon", false));
            Assert.DoesNotContain("伤害+", msg);
            Assert.DoesNotContain("团队增益展开", msg);
        }

        // ============================================================================================
        // ④ 全类别横切：账本每条加成都在、段不重复、长度不夸张
        // ============================================================================================

        [Fact]
        public void EveryStatSpec_AppearsInNotice_NoDuplicateSegments_LengthBounded()
        {
            foreach (string soulId in s_allSoulIds)
            {
                string category = CategoryOf(soulId);
                // 兽/Boss 按运行时 morph 成功传入（化为本体）；器档 morph=false 由 Core 配词（护甲 = 空串）。
                bool morph = category == "beast" || category == "boss";
                string word = TrueBodyRules.VisualWordFor(soulId, category, morph);
                string msg = TrueBodyRules.BuildOpenNotice(soulId, category, TrueBodyRules.DurationSeconds, word, 0);

                foreach (var spec in TrueBodyRules.TrueBodyStatsFor(soulId, category))
                {
                    string label = spec.DisplayName.Replace("真身·", "");
                    Assert.True(label.Length > 0, soulId + " 账本规格缺显示名");
                    Assert.Contains(label, msg);
                    if (spec.Stat != StatusStat.KnockbackImmune)
                        Assert.Contains(N(spec.Value), msg);
                }

                Assert.StartsWith(TrueBodyRules.OpenNoticeHead, msg);
                string body = msg.Substring(TrueBodyRules.OpenNoticeHead.Length);
                string gainPart;
                if (word.Length > 0)
                {
                    int comma = body.IndexOf('，');
                    Assert.True(comma > 0, soulId + " 提示缺视觉档分隔逗号：" + msg);
                    Assert.EndsWith("，" + word + Sec(TrueBodyRules.DurationSeconds), msg);
                    gainPart = body.Substring(0, comma);
                }
                else
                {
                    // 视觉词为空（护甲）⇒ 不得出现逗号/空括号，秒数直接接在增益段后
                    Assert.DoesNotContain("，", msg);
                    Assert.DoesNotContain("（）", msg);
                    Assert.EndsWith(Sec(TrueBodyRules.DurationSeconds), msg);
                    gainPart = body.Substring(0, body.Length - Sec(TrueBodyRules.DurationSeconds).Length);
                }
                string[] segs = gainPart.Split(' ');
                for (int i = 0; i < segs.Length; i++)
                    Assert.False(string.IsNullOrEmpty(segs[i]), soulId + " 提示含空段：" + msg);
                Assert.Equal(segs.Length, new HashSet<string>(segs).Count); // 同段不得列两遍

                Assert.True(msg.Length <= 60, soulId + " 提示过长（" + msg.Length + " 字）：" + msg);
            }
        }

        // ============================================================================================
        // ⑤ 时长 / 收回件数 / 视觉档（宿主传参语义）
        // ============================================================================================

        [Fact]
        public void Duration_ComesFromArgument_NotHardcoded()
        {
            string shortMsg = TrueBodyRules.BuildOpenNotice("W01", "weapon", 12f, TrueBodyRules.VisualWordFor("W01", "weapon", false), 0);
            Assert.Contains(Sec(12f), shortMsg);
            Assert.DoesNotContain("25", shortMsg);
            Assert.DoesNotContain(Sec(TrueBodyRules.DurationSeconds), shortMsg);

            Assert.Contains(Sec(120.5f), TrueBodyRules.BuildOpenNotice("W01", "weapon", 120.5f, TrueBodyRules.VisualWordFor("W01", "weapon", false), 0));
            Assert.Contains(Sec(1f), TrueBodyRules.BuildOpenNotice("W01", "weapon", 1f, TrueBodyRules.VisualWordFor("W01", "weapon", false), 0));
        }

        [Fact]
        public void StowedHandItems_TailOnlyWhenPositive()
        {
            string none = TrueBodyRules.BuildOpenNotice("B05", "beast", TrueBodyRules.DurationSeconds, TrueBodyRules.VisualWordFor("B05", "beast", true), 0);
            Assert.DoesNotContain("已收回手持件", none);
            Assert.DoesNotContain("已收回手持件",
                TrueBodyRules.BuildOpenNotice("B05", "beast", TrueBodyRules.DurationSeconds, TrueBodyRules.VisualWordFor("B05", "beast", true), -3));

            string two = TrueBodyRules.BuildOpenNotice("B05", "beast", TrueBodyRules.DurationSeconds, TrueBodyRules.VisualWordFor("B05", "beast", true), 2);
            Assert.EndsWith(Sec(TrueBodyRules.DurationSeconds) + "（已收回手持件 2 件）", two);
            Assert.Equal(none + "（已收回手持件 2 件）", two); // 只追加尾巴，增益段/视觉档/秒数一字不动
        }

        [Theory]
        [InlineData("化为本体")]
        [InlineData("武魂覆刃")]
        [InlineData("体型放大")]
        [InlineData("武魂附弓")]
        [InlineData("武魂附弩")]
        [InlineData("武魂附杖")]
        [InlineData("武魂覆盾")]
        public void VisualWord_ThreeVariantsPassThrough(string visualWord)
        {
            string msg = TrueBodyRules.BuildOpenNotice("B05", "beast", TrueBodyRules.DurationSeconds, visualWord, 0);
            Assert.Contains("，" + visualWord + Sec(TrueBodyRules.DurationSeconds), msg);
        }

        // ============================================================================================
        // ⑤-b 视觉档配词单源（TrueBodyRules.VisualWordFor，truebody-words-fallcushion 尘拍板）
        // ============================================================================================

        [Theory]
        [InlineData("W01", "武魂覆刃")] // 单手近战
        [InlineData("W06", "武魂覆刃")]
        [InlineData("W19", "武魂覆刃")] // 双手
        [InlineData("W20", "武魂覆刃")]
        [InlineData("W07", "武魂附弓")]
        [InlineData("W08", "武魂附弩")]
        [InlineData("W10", "武魂附杖")]
        [InlineData("W11", "")]         // 护甲：没有光 ⇒ 不显示视觉词
        [InlineData("W12", "")]
        [InlineData("W13", "")]
        [InlineData("W18", "武魂覆盾")]
        [InlineData("W15", "武魂覆刃")] // 辅助工具沿用
        [InlineData("W16", "武魂覆刃")]
        [InlineData("W17", "武魂覆刃")]
        [InlineData("W22", "武魂覆刃")] // 辅助食物沿用
        public void VisualWordFor_VesselArchetypeTable(string soulId, string expected)
        {
            Assert.Equal(expected, TrueBodyRules.VisualWordFor(soulId, "weapon", false));
        }

        [Theory]
        [InlineData("B05", "beast")]
        [InlineData("S01", "boss")]
        public void VisualWordFor_BeastBoss_MorphTrueIsMorph_FalseFallsBackToScale(string soulId, string category)
        {
            Assert.Equal("化为本体", TrueBodyRules.VisualWordFor(soulId, category, true));
            Assert.Equal("体型放大", TrueBodyRules.VisualWordFor(soulId, category, false));
        }

        [Fact]
        public void VisualWordFor_MorphFlagWinsOverArchetype()
        {
            // 与旧宿主三选一同一优先序：morph 成功 ⇒ 化为本体（不论类别）
            Assert.Equal("化为本体", TrueBodyRules.VisualWordFor("W01", "weapon", true));
        }

        [Fact]
        public void Armor_NoVisualWord_CleanNotice_NoTrailingComma_NoEmptyParens()
        {
            foreach (string soulId in new[] { "W11", "W12", "W13" })
            {
                string word = TrueBodyRules.VisualWordFor(soulId, "weapon", false);
                Assert.Equal("", word);
                string msg = TrueBodyRules.BuildOpenNotice(soulId, "weapon", TrueBodyRules.DurationSeconds, word, 0);
                Assert.DoesNotContain("，", msg);
                Assert.DoesNotContain("（）", msg);
                Assert.DoesNotContain("武魂", msg.Substring(TrueBodyRules.OpenNoticeHead.Length));
                Assert.EndsWith(Sec(TrueBodyRules.DurationSeconds), msg);
                Assert.Contains("减伤", msg);
                Assert.Contains("反伤+", msg);
            }
        }

        [Fact]
        public void BuildOpenNotice_EmptyVisualWord_Clean_AndWhitespaceTreatedAsEmpty()
        {
            string expected = "武魂真身！伤害+" + N(TrueBodyRules.BaseDamagePct) + "%"
                + " 减伤" + N(TrueBodyRules.DefenseDamageTakenPct) + "%"
                + " 反伤+" + N(TrueBodyRules.DefenseReflectPct) + "%"
                + Sec(TrueBodyRules.DurationSeconds);
            Assert.Equal(expected, TrueBodyRules.BuildOpenNotice("W11", "weapon", TrueBodyRules.DurationSeconds, "", 0));
            Assert.Equal(expected, TrueBodyRules.BuildOpenNotice("W11", "weapon", TrueBodyRules.DurationSeconds, null, 0));
            Assert.Equal(expected, TrueBodyRules.BuildOpenNotice("W11", "weapon", TrueBodyRules.DurationSeconds, "   ", 0));
        }

        // ============================================================================================
        // ⑥ 源码锁（宿主只调 Core 整句；Core 拼装器现算全部规则入口、无手写数字）
        // ============================================================================================

        [Fact]
        public void SourceLock_SkillSystemDelegatesOpenNoticeToCore()
        {
            string skill = StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(skill, "public static bool TrueBody(SoulState soul, Player player)");

            string call = "DouluoPlugin.ShowMsg(TrueBodyRules.BuildOpenNotice(soul.SoulId, soul.SoulCategory, durationSeconds, visualPart, stowedHandItems));";
            Assert.Contains(call, body);
            Assert.Equal(1, CountOf(skill, "TrueBodyRules.BuildOpenNotice("));

            // 宿主不再自己拼提示（旧副本绝迹：抬头 / 增伤段 / 秒数文本 / 辅助分支 / 收回尾巴）
            Assert.DoesNotContain("DouluoPlugin.ShowMsg(\"武魂真身！\"", body);
            Assert.DoesNotContain("dmgPart", body);
            Assert.DoesNotContain("durationText", body);
            Assert.DoesNotContain("团队增益展开", body);
            Assert.DoesNotContain("已收回手持件", body);
            Assert.DoesNotContain("BaseDamagePctFor", body);
            Assert.DoesNotContain("伤害+", body);
            Assert.DoesNotContain("回血+", body);

            // 宿主侧只留「调 Core 单源配词」（morph 是运行时事实，传入 Core 算词），且被 ShowMsg 消费
            Assert.Contains("string visualPart = TrueBodyRules.VisualWordFor(soul.SoulId, soul.SoulCategory, morph);", body);
            Assert.Equal(1, CountOf(body, "visualPart ="));
            Assert.Equal(1, CountOf(body, "TrueBodyRules.VisualWordFor("));
            // 反向锁：宿主不得手写任何视觉档词字面量（词表/switch 只在 Core 单源）
            foreach (string literal in new[] { "化为本体", "体型放大", "武魂覆刃", "武魂附弓", "武魂附弩", "武魂附杖", "武魂覆盾" })
                Assert.DoesNotContain("\"" + literal + "\"", body);

            // 实参逐项锁：时长必须传解析后的局部变量 durationSeconds（禁字面量 300 / 25）
            Assert.DoesNotContain("BuildOpenNotice(soul.SoulId, soul.SoulCategory, 300f", skill);
            Assert.DoesNotContain("BuildOpenNotice(soul.SoulId, soul.SoulCategory, 25f", skill);
            Assert.DoesNotContain("BuildOpenNotice(\"W", skill);
        }

        /// <summary>
        /// 视觉档词表/类别 switch 单源在 Core：TrueBodyRules.VisualWordFor 覆盖 11 档枚举、
        /// 器档判定转调 BeastScaleRules.IsVesselArchetype、类别判定转调 ArchetypeRules.Classify（禁新造第二份分类逻辑），
        /// 且 6 个视觉词字面量只在 Core 常量上定义（值逐字钉死）。
        /// </summary>
        [Fact]
        public void SourceLock_VisualWordTableLivesInCoreOnly()
        {
            string core = StripComments(ReadSource("src", "Core", "TrueBodyRules.cs"));
            string body = SourceLockKit.ExtractMethodBody(core,
                "public static string VisualWordFor(string soulId, string category, bool morph)");
            Assert.NotEmpty(body);
            Assert.Contains("if (morph) return VisualWordMorph;", body);
            Assert.Contains("if (!BeastScaleRules.IsVesselArchetype(soulId, category)) return VisualWordScale;", body);
            Assert.Contains("switch (ArchetypeRules.Classify(soulId, category))", body);
            foreach (string arch in new[]
                     {
                         "OffenseMelee", "OffenseTwoHanded", "OffenseBow", "OffenseCrossbow", "OffenseStaff",
                         "DefenseArmor", "DefenseShield", "SupportTool", "SupportFood"
                     })
                Assert.Contains("case WuhunArchetype." + arch + ":", body);
            // 兽/Boss 不进器档 switch（它们的视觉档只由 morph 成功/失败决定）
            Assert.DoesNotContain("case WuhunArchetype.Beast", body);
            Assert.DoesNotContain("case WuhunArchetype.Boss", body);
            // 护甲分支必须返回空串（没有光 ⇒ 提示里不显示视觉词）
            Assert.Contains("case WuhunArchetype.DefenseArmor: return \"\";", body);

            // 词字面量只在 Core 常量上定义（值逐字钉死；宿主/其它文件不得第二份）
            AssertEqualConst(core, "VisualWordMorph", "化为本体");
            AssertEqualConst(core, "VisualWordScale", "体型放大");
            AssertEqualConst(core, "VisualWordBlade", "武魂覆刃");
            AssertEqualConst(core, "VisualWordBow", "武魂附弓");
            AssertEqualConst(core, "VisualWordCrossbow", "武魂附弩");
            AssertEqualConst(core, "VisualWordStaff", "武魂附杖");
            AssertEqualConst(core, "VisualWordShield", "武魂覆盾");
            string skill = StripComments(ReadSource("src", "SkillSystem.cs"));
            Assert.DoesNotContain("class VisualWord", skill);
            Assert.DoesNotContain("武魂附弓", skill);
            Assert.DoesNotContain("武魂附弩", skill);
            Assert.DoesNotContain("武魂附杖", skill);
            Assert.DoesNotContain("武魂覆盾", skill);
        }

        private static void AssertEqualConst(string core, string name, string expected)
        {
            Assert.Contains("public const string " + name + " = \"" + expected + "\";", core);
        }

        [Fact]
        public void SourceLock_CoreBuilderConsumesEveryRuleEntry()
        {
            string core = StripComments(ReadSource("src", "Core", "TrueBodyRules.cs"));
            string body = SourceLockKit.ExtractMethodBody(core,
                "public static string BuildOpenNotice(string soulId, string category, float durationSeconds, string visualWord, int stowedHandItems)");
            Assert.Contains("TrueBodyStatsFor(", body);
            Assert.Contains("SupportAuraFor(", body);
            Assert.Contains("AppendOpenNoticeWeapon(parts, soulId, category);", body);

            string aura = SourceLockKit.ExtractMethodBody(core,
                "private static void AppendOpenNoticeAura(List<string> parts, SupportAuraSpec aura)");
            Assert.Contains("aura.Radius", aura);
            Assert.Contains("aura.HpRegen", aura);
            Assert.Contains("aura.SpiritRegen", aura);
            Assert.Contains("aura.StaminaRegen", aura);
            Assert.Contains("aura.ResAllPct", aura);

            string weapon = SourceLockKit.ExtractMethodBody(core,
                "private static void AppendOpenNoticeWeapon(List<string> parts, string soulId, string category)");
            Assert.Contains("WeaponFactorsFor(", weapon);
            Assert.Contains("ProjectileSpecFor(", weapon);
            Assert.Contains("ParrySpecFor(", weapon);
            Assert.Contains("FoodSpecFor(", weapon);
            Assert.Contains("ReloadMultiplier", weapon);
            Assert.Contains("BlockPowerMultiplier", weapon);
            Assert.Contains("ProjectilesExtra", weapon);
            Assert.Contains("SpeedMultiplier", weapon);
            Assert.Contains("TtlMultiplier", weapon);
            Assert.Contains("PierceTargetCount", weapon);
            Assert.Contains("WindowExtensionSeconds", weapon);
            Assert.Contains("InitialCharges", weapon);
            Assert.Contains("FoodValueMultiplier", weapon);
        }

        /// <summary>
        /// 提示拼装区段（Core）内出现白名单外的数值字面量即红（数值必须从 TrueBodyRules 常量/规格现算）。
        /// 白名单：0 / 0f（循环与有无比对）、1f（因子恒等判据）、100f（因子→百分点量纲基数）。
        /// 字符串字面量先整体遮掉（"0.#" 格式串里的数字不是代码常量）。
        /// </summary>
        [Fact]
        public void SourceLock_ComposerRegionHasNoHandwrittenNumbers()
        {
            string raw = ReadSource("src", "Core", "TrueBodyRules.cs");
            int start = raw.IndexOf("// ---------- 真身开启中央提示拼装", StringComparison.Ordinal);
            Assert.True(start > 0, "TrueBodyRules.cs 缺提示拼装区段起始锚点（改名需同步本测试）");
            int end = raw.IndexOf("// ---------- 各档键集", start, StringComparison.Ordinal);
            Assert.True(end > start, "TrueBodyRules.cs 缺提示拼装区段结束锚点");
            string region = MaskStringLiterals(StripComments(raw.Substring(start, end - start)));

            var offenders = new List<string>();
            foreach (Match m in Regex.Matches(region, @"(?<![\w.])(\d+(?:\.\d+)?[fF]?)(?![\w.])"))
            {
                string lit = m.Value;
                bool allowed = lit == "0" || lit == "0f" || lit == "1f" || lit == "100f";
                if (!allowed && !offenders.Contains(lit)) offenders.Add(lit);
            }
            Assert.True(offenders.Count == 0,
                "真身提示拼装区段出现白名单外的数值字面量：" + string.Join(", ", offenders) +
                "（数值必须从 TrueBodyRules 常量/规格现算，禁在拼装器写第二份策划数字）");
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static string StripComments(string text) => SourceLockKit.StripComments(text);
        private static string MaskStringLiterals(string text) => SourceLockKit.MaskStringLiterals(text);

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(testFile) ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }
    }
}
