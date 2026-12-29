using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 描述补全收尾批 · 批 B（§5 payload / §6 delivery）
    // 口径：全部按**运行期形态**（SkillBaselineFile.Load(v4)）跑 Generate；计数一律动态复算。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class DescCompletionBatchBTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static IReadOnlyList<SkillDefV3> LoadV4()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult r = SkillBaselineFile.Load(path);
            Assert.True(r.Ok, "v4 内置库载入失败：" + r.Status + " " + r.Error);
            return r.Defs;
        }

        private static List<SkillDefV3> AutoRows()
        {
            var rows = new List<SkillDefV3>();
            IReadOnlyList<SkillDefV3> defs = LoadV4();
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i].DescAuto) rows.Add(defs[i]);
            }
            return rows;
        }

        private static SkillDefV3 Find(string id)
        {
            IReadOnlyList<SkillDefV3> defs = LoadV4();
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i].SkillId == id) return defs[i];
            }
            Assert.Fail("库里找不到技能：" + id);
            return null;
        }

        private static int CountOccurrences(string haystack, string needle)
        {
            int n = 0, idx = 0;
            while (true)
            {
                int hit = haystack.IndexOf(needle, idx, StringComparison.Ordinal);
                if (hit < 0) return n;
                n++;
                idx = hit + needle.Length;
            }
        }

        private static string P(SkillDefV3 def, string payloadKey, string key)
        {
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                SkillDefPayloadV3 p = def.Payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.ApplyBuff) continue;
                string v;
                if (p.Params != null && p.Params.TryGetValue(key, out v)) return v;
            }
            return null;
        }

        // ---------------------------------------------------------------- §5 #3 stat2/value2（88 行）

        [Fact]
        public void Buff_SecondStat_RendersAndExcludesConversionRows()
        {
            int rendered = 0;
            var bad = new List<string>();
            foreach (SkillDefV3 d in AutoRows())
            {
                foreach (SkillDefPayloadV3 p in d.Payloads)
                {
                    if (p == null || p.Kind != SkillPayloadKind.ApplyBuff || p.Params == null) continue;
                    string stat2;
                    if (!p.Params.TryGetValue("stat2", out stat2)) continue;
                    string desc = SkillForgeDescription.Generate(d);
                    if (string.Equals(stat2.Trim(), "damage_convert_type", StringComparison.Ordinal))
                    {
                        // 转换行的 stat2 是元素编码：必须**不**出现「转换元素」
                        if (desc.Contains("转换元素")) bad.Add(d.SkillId + "（转换行误渲 stat2）");
                        continue;
                    }
                    rendered++;
                    // 第二维数值必须落地（+value2），且**不许**把英文 wire 甩给玩家
                    string value2;
                    p.Params.TryGetValue("value2", out value2);
                    if (!string.IsNullOrEmpty(value2) && !desc.Contains("+" + value2.Trim()))
                        bad.Add(d.SkillId + "（缺 stat2 数值 +" + value2 + "）");
                    if (desc.Contains("_pct") || desc.Contains("_flat"))
                        bad.Add(d.SkillId + "（stat2 漏成英文 wire）");
                }
            }
            Assert.Equal(88, rendered);                    // 复算值（N1 勘误口径）
            Assert.True(bad.Count == 0, "stat2 渲染错位：" + string.Join(" | ", bad));

            // 样例：W01_A04a = 攻击速度 +40%（[规格同步 · 2026-12-25 组合拳批] 20→40） + 伤害加成 +20%
            string w01 = SkillForgeDescription.Generate(Find("W01_A04a"));
            Assert.Contains("攻击速度 +40%", w01);
            Assert.Contains("伤害加成 +20%", w01);
            // 转换行样例：W01_A10a 只讲转换，不讲第二维
            string conv = SkillForgeDescription.Generate(Find("W01_A10a"));
            Assert.Contains("从原类型转为", conv);
            Assert.DoesNotContain("转换元素", conv);
        }

        // ---------------------------------------------------------------- §5 #9 max_stacks（7 行）

        [Fact]
        public void Buff_MaxStacks_RendersSevenRowsAndSkipsLegacyChargeStats()
        {
            var rows = new List<string>();
            foreach (SkillDefV3 d in AutoRows())
            {
                if (SkillForgeDescription.Generate(d).Contains("（不叠加）")) rows.Add(d.SkillId);
            }
            Assert.Equal(7, rows.Count);                   // 复算值（10 行 13 实例 − 旧三 charge stat 3 行）
            Assert.Contains("W02_A07a", rows);
            Assert.Contains("SHARED_HASTE", rows);

            // 旧三 charge stat 三行：max_stacks 是次数源，禁止再说「不叠加」
            string[] skipped = { "W04_A07a", "W06_A05a", "W06_A09a" };
            foreach (string id in skipped)
            {
                Assert.DoesNotContain("（不叠加）", SkillForgeDescription.Generate(Find(id)));
            }
        }

        // ---------------------------------------------------------------- §5 #11 转换次数（5 行）

        [Fact]
        public void ElementConvert_AttackCharges_RendersFiveRows()
        {
            var rows = new List<string>();
            foreach (SkillDefV3 d in AutoRows())
            {
                string desc = SkillForgeDescription.Generate(d);
                if (desc.Contains("接下来 4 次攻击有效")) rows.Add(d.SkillId);
            }
            Assert.Equal(5, rows.Count);                   // W01_A10b/W02_A09b/W02_A10b/W03_A10b/W03_A11b
            string[] expected = { "W01_A10b", "W02_A09b", "W02_A10b", "W03_A10b", "W03_A11b" };
            foreach (string id in expected) Assert.Contains(id, rows);
            // 无 charges 的转换行不许凭空说次数
            Assert.DoesNotContain("接下来", SkillForgeDescription.Generate(Find("W01_A10a")));
        }

        // ---------------------------------------------------------------- §5 #16 apply_buff.radius（3 行）

        [Fact]
        public void Buff_Radius_SaysAuraRadiusThreeRows()
        {
            var rows = new List<string>();
            foreach (SkillDefV3 d in AutoRows())
            {
                if (SkillForgeDescription.Generate(d).Contains("米内友军生效")) rows.Add(d.SkillId);
            }
            // 2026-12-22 自动描述四条登记不修项（光环半径去重）：目标层已是同半径友军圈时效果行不再重复半径
            // ⇒ 只剩 SHARED_WARCRY（目标层是 10 米敌人圈 + 效果行 10 米友军光环，语义不同必须两处分说）。
            Assert.Single(rows);
            Assert.Contains("SHARED_WARCRY", rows);
            Assert.Contains("半径 10 米内友军生效", SkillForgeDescription.Generate(Find("SHARED_WARCRY")));
            string shield = SkillForgeDescription.Generate(Find("W10_A06a"));
            // [规格同步 · 2026-12-25 组合拳批] W10_A06a 护盾 value 180→360
            Assert.Contains("护盾 +360，持续 12 秒\n影响以自身为中心、半径 8 米内的友军", shield);
            Assert.DoesNotContain("米内友军生效", shield);
            Assert.Equal(1, CountOccurrences(shield, "半径 8 米"));
            string haste = SkillForgeDescription.Generate(Find("W10_A08a"));
            Assert.DoesNotContain("米内友军生效", haste);
            Assert.Equal(1, CountOccurrences(haste, "半径 8 米"));
        }

        // ---------------------------------------------------------------- §5 #4 stagger（41 → 5 行，倍率）
        // [规格同步 · 2026-12-22 负分调值] 甲组 36 条（B01~B28_A01a / S01~S08_A01a）删其 empower.attack_payload
        // 的 stagger 键 ⇒ auto 文案不再出现「削韧 ×」：41 → **5**（原 2×39 + 3×2 的 39 去掉 36 条，剩 3×2 + 2×3）。

        [Fact]
        public void Damage_Stagger_SaysMultiplierNotPoints()
        {
            int rows = 0;
            foreach (SkillDefV3 d in AutoRows())
            {
                string desc = SkillForgeDescription.Generate(d);
                if (desc.Contains("削韧 ×")) rows++;
                Assert.DoesNotContain("额外削韧", desc);
            }
            Assert.Equal(5, rows);                         // 复算值（调值后）：余 5 行仍带 stagger 键
            Assert.Contains("削韧 ×2", SkillForgeDescription.Generate(Find("W03_A04a")));
            Assert.Contains("削韧 ×3", SkillForgeDescription.Generate(Find("W15_A03a")));
        }

        // ---------------------------------------------------------------- §5 #27 knockback / #19 flat

        [Fact]
        public void Damage_KnockbackAndFlat_Render()
        {
            int kb = 0, flat = 0;
            foreach (SkillDefV3 d in AutoRows())
            {
                string desc = SkillForgeDescription.Generate(d);
                if (desc.Contains("击退 ×")) kb++;
                if (desc.Contains("额外固定伤害 +")) flat++;
            }
            Assert.Equal(1, kb);                           // W15_A02a
            // legacy 退役批·R1b（A11 甲折算 +0.30）：W08_A01a/b 的 flat 15 已折进 scale（2.79→3.09 / 1.89→2.19），
            // 库内已无 flat 键 ⇒ 「额外固定伤害 +N」渲染条数 2 → **0**（生成器 flat 句随键消失，不靠关旧开关）。
            Assert.Equal(0, flat);
            Assert.Contains("击退 ×1", SkillForgeDescription.Generate(Find("W15_A02a")));
            Assert.DoesNotContain("额外固定伤害", SkillForgeDescription.Generate(Find("W08_A01a")));
            // [规格同步 · 2026-12-22 负分调值] W08_A01a 赋能 scale 3.09 → 1.61（生成串随参数）
            Assert.Contains("1.61×", SkillForgeDescription.Generate(Find("W08_A01a")));
        }

        // ---------------------------------------------------------------- §6 delivery

        [Fact]
        public void Delivery_ZoneDrain_SaysPctAndHpFloor()
        {
            int spirit = 0, hp = 0;
            foreach (SkillDefV3 d in AutoRows())
            {
                if (d.Delivery != SkillDelivery.PersistentZone) continue;
                string desc = SkillForgeDescription.Generate(d);
                string spiritPct, hpPct;
                d.DeliveryParams.TryGetValue("drain_spirit_pct", out spiritPct);
                d.DeliveryParams.TryGetValue("drain_hp_pct", out hpPct);
                bool hasSpirit = !string.IsNullOrEmpty(spiritPct);
                bool hasHp = !string.IsNullOrEmpty(hpPct);
                if (hasSpirit) { spirit++; Assert.Contains("每秒消耗魂力上限的", desc); }
                if (hasHp) { hp++; Assert.Contains("每秒消耗生命上限的", desc); Assert.Contains("绝不扣死", desc); }
            }
            // [规格同步 · 2026-12-26 恢复持续扣魂] 尘拍板恢复 41 条 drain ⇒ auto 行 15 条带魂力扣量、1 条带生命扣量（W05_A03a）
            Assert.Equal(15, spirit);
            Assert.Equal(1, hp);
            // 「付不起则区域解散」句随 drain 清零自然退场；开关期「再按一次立即解散」措辞仍在。
            Assert.Contains("再按一次立即解散", SkillForgeDescription.Generate(Find("W05_A03a")));
        }

        [Fact]
        public void Delivery_ZoneTick_SpeaksOnlyWhenNotOne()
        {
            // 适配器对全部 24 条领域行回填 tick_interval=1 ⇒ 只有 ≠1 的 W10_A04a 出句（否则 24 行噪声）。
            var rows = new List<string>();
            foreach (SkillDefV3 d in AutoRows())
            {
                if (SkillForgeDescription.Generate(d).Contains("秒结算一次")) rows.Add(d.SkillId);
            }
            Assert.Single(rows);
            Assert.Contains("W10_A04a", rows);
            Assert.Contains("每 0.8 秒结算一次", SkillForgeDescription.Generate(Find("W10_A04a")));

            // 踩踏陷阱：只有 W07_A07a（trap）
            var traps = new List<string>();
            foreach (SkillDefV3 d in AutoRows())
            {
                if (SkillForgeDescription.Generate(d).Contains("敌人踏入即触发")) traps.Add(d.SkillId);
            }
            Assert.Single(traps);
            Assert.Contains("W07_A07a", traps);
        }

        [Fact]
        public void Delivery_Dash_SaysDistanceModeAndTeleport()
        {
            int dash = 0, inputDirection = 0, teleport = 0;
            foreach (SkillDefV3 d in AutoRows())
            {
                if (d.Delivery != SkillDelivery.DashMove) continue;
                dash++;
                string desc = SkillForgeDescription.Generate(d);
                Assert.DoesNotContain("向目标方向冲刺", desc);
                string mode;
                d.DeliveryParams.TryGetValue("distance_mode", out mode);
                if (string.Equals(mode, "input_direction", StringComparison.Ordinal))
                {
                    inputDirection++;
                    Assert.Contains("沿移动输入方向", desc);
                }
                string speed;
                d.DeliveryParams.TryGetValue("speed", out speed);
                if (string.IsNullOrEmpty(speed))
                {
                    teleport++;
                    string form;
                    d.DeliveryParams.TryGetValue("mode", out form);
                    if (string.Equals(form, "charge", StringComparison.Ordinal))
                    {
                        // 冲撞形态（form=charge）：运行期是突进撞人 ⇒ 措辞「冲撞」不再说「瞬移（冲撞）」
                        Assert.Contains("冲撞", desc);
                        Assert.DoesNotContain("瞬移", desc);
                        Assert.DoesNotContain("（冲撞）", desc);
                    }
                    else
                    {
                        Assert.Contains("瞬移", desc);
                    }
                }
            }
            Assert.Equal(7, dash);
            Assert.Equal(2, inputDirection);               // W06_A05a / SHARED_BLINK
            Assert.Equal(3, teleport);                      // W04_A01a / W06_A05a / SHARED_BLINK
            Assert.Contains("沿移动输入方向瞬移 14 米（幽影闪袭）", SkillForgeDescription.Generate(Find("W06_A05a")));
            Assert.Contains("向鼠标所指方向冲刺 12 米", SkillForgeDescription.Generate(Find("W01_A04a")));
            Assert.Contains("向前冲撞 16 米", SkillForgeDescription.Generate(Find("W04_A01a")));
            Assert.DoesNotContain("向前瞬移 16 米（冲撞）", SkillForgeDescription.Generate(Find("W04_A01a")));
        }

        [Fact]
        public void Delivery_ProjectileShapeFallHitRadiusAndPierce()
        {
            int proj = 0, shape = 0, fall = 0, hitRadius = 0, pierce = 0;
            foreach (SkillDefV3 d in AutoRows())
            {
                if (d.Delivery != SkillDelivery.Projectile) continue;
                proj++;
                string desc = SkillForgeDescription.Generate(d);
                string wf, pf, fallRaw, hr, pc;
                d.DeliveryParams.TryGetValue("weapon_prefab", out wf);
                d.DeliveryParams.TryGetValue("prefab", out pf);
                d.DeliveryParams.TryGetValue("fall", out fallRaw);
                d.DeliveryParams.TryGetValue("hit_radius", out hr);
                d.DeliveryParams.TryGetValue("pierce", out pc);
                if (!string.IsNullOrEmpty(wf) || !string.IsNullOrEmpty(pf)) { shape++; Assert.Contains("造型", desc); }
                if (fallRaw == "1") { fall++; Assert.Contains("高空砸下", desc); }
                if (!string.IsNullOrEmpty(hr)) { hitRadius++; Assert.Contains("命中半径", desc); }
                if (pc == "1") { pierce++; Assert.Contains("可穿透目标", desc); }
            }
            // 6 → 7（模块组装化批 B5a：W01_A02a 由 legacy 无载体引导改投送 projectile 且 desc_auto=true）
            Assert.Equal(7, proj);
            Assert.Equal(6, shape);
            Assert.Equal(5, fall);
            Assert.Equal(5, hitRadius);
            Assert.Equal(1, pierce);

            Assert.Contains("铁剑造型", SkillForgeDescription.Generate(Find("W01_A12a")));
            Assert.Contains("从 24 米高空砸下", SkillForgeDescription.Generate(Find("W01_A12a")));
            Assert.Contains("原版燧石投矛造型", SkillForgeDescription.Generate(Find("W18_A03a")));
            Assert.Contains("可穿透目标", SkillForgeDescription.Generate(Find("W18_A03a")));
        }

        // ---------------------------------------------------------------- §5 #26 composition（1 行）

        [Fact]
        public void Damage_Composition_ReplacesSingleTypeAndKeepsWetNotesPerPart()
        {
            string desc = SkillForgeDescription.Generate(Find("W10_A09a"));
            Assert.Contains("火焰 25%", desc);
            Assert.Contains("冰霜 25%", desc);
            Assert.Contains("雷电 25%", desc);
            Assert.Contains("毒素 25%", desc);
            // 旧假话「（火焰）（对潮湿目标减半）」是单类型口径：现在火焰占比句在前，仍是真话；
            // 关键是不能只有一个「火焰」类型。
            Assert.DoesNotContain("（火焰）（对潮湿目标减半）", desc);
            // P3 §4.2（裁决④）归并成**一个**括号，成员按在场类型动态枚举、效应词仍出自同一 switch：
            Assert.Contains("（对潮湿目标：火焰减半，冰霜、雷电 1.5 倍）", desc);
            Assert.DoesNotContain("（对潮湿目标减半）", desc);    // 单规则组句形不再单独出现
            Assert.DoesNotContain("（对潮湿目标 1.5 倍）", desc);
            // 归并后仍只有一个潮湿括号（不印两段），且「1.5 倍」只出现一次
            Assert.Equal(1, CountOccurrences(desc, "（对潮湿目标"));
            Assert.Equal(1, CountOccurrences(desc, "1.5 倍"));

            // 全库只有这一行有 composition
            int rows = 0;
            foreach (SkillDefV3 d in AutoRows())
            {
                if (SkillForgeDescription.Generate(d).Contains(" 25%")) rows++;
            }
            Assert.Equal(1, rows);
        }
    }
}
