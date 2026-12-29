using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 机制补齐波 · 批 3 · S1 · P1-12：开关技的常驻 buff 时长跟随开关（5 例）。
    ///
    /// 规格：mechanism-wave-batch3-spec.md R2 §2.3（T1-T4）/ §6 用例清单。
    /// 单源：`SkillToggleRules.BindDurationToToggle(hasDuration, toggleOpenable, isSelf, fallback)`（4 参真值表）；
    /// 宿主 `SkillPayloadExecutor.ExecuteApplyBuff` 只调它，禁内联三目。本文件用**真实编译出的计划**
    /// （`PayloadPlan.HasDuration` + `Plan.Extras.Toggle` → `ToConfig`）复现宿主的四个输入，保证解析链一致。
    /// </summary>
    public sealed class SkillToggleDurationTests
    {
        /// <summary>T1：开关技 + 未写 duration + 目标=自身 ⇒ ∞（开→挂、关/到期/资源尽/死亡/换魂→摘）。</summary>
        [Fact]
        public void ToggleNoDuration_Self_IsInfinite()
        {
            SkillPrimitivePlan plan = Compile(ToggleBuffDef("CUST_TOG_INF", duration: null));
            PayloadPlan p = plan.Payloads[0];
            Assert.False(p.HasDuration, "未写 duration 时 HasDuration 必须为 false");

            float dur = SkillToggleRules.BindDurationToToggle(p.HasDuration, Openable(plan), true, Fallback(p));
            Assert.True(float.IsPositiveInfinity(dur));
        }

        /// <summary>T2：开关技 + 显式 duration=20 ⇒ 20 秒（作者显式胜；质量缩放仍按原作者时长口径）。</summary>
        [Fact]
        public void ToggleExplicitDuration_Wins()
        {
            SkillPrimitivePlan plan = Compile(ToggleBuffDef("CUST_TOG_20", duration: "20"));
            PayloadPlan p = plan.Payloads[0];
            Assert.True(p.HasDuration);

            float dur = SkillToggleRules.BindDurationToToggle(p.HasDuration, Openable(plan), true, Fallback(p));
            Assert.Equal(20f, dur, 3);
        }

        /// <summary>T3：非开关技（toggle==null）+ 未写 duration ⇒ 旧行为 10 秒（DefaultShieldDurationSeconds，逐字节不变）。</summary>
        [Fact]
        public void NonToggle_NoDuration_FallsBack()
        {
            SkillPrimitivePlan plan = Compile(ToggleBuffDef("CUST_TOG_NONE", duration: null, withToggle: false));
            PayloadPlan p = plan.Payloads[0];
            Assert.False(p.HasDuration);
            Assert.True(plan.Extras == null || plan.Extras.Toggle == null, "非开关技不得带 toggle 块");

            float dur = SkillToggleRules.BindDurationToToggle(p.HasDuration, Openable(plan), true, Fallback(p));
            Assert.Equal(SkillEntityParamKeys.DefaultShieldDurationSeconds, dur, 3);
        }

        /// <summary>
        /// T4：开关技 + 友军目标（isSelf=false）⇒ 仍按缺省时长（友军账本不在本开关退出清理链里，∞ 会永久泄漏）。
        /// </summary>
        [Fact]
        public void ToggleAlly_KeepsFallback()
        {
            SkillPrimitivePlan plan = Compile(ToggleBuffDef("CUST_TOG_ALLY", duration: null));
            PayloadPlan p = plan.Payloads[0];
            Assert.False(p.HasDuration);
            Assert.True(Openable(plan));

            float dur = SkillToggleRules.BindDurationToToggle(p.HasDuration, Openable(plan), false, Fallback(p));
            Assert.Equal(SkillEntityParamKeys.DefaultShieldDurationSeconds, dur, 3);
        }

        /// <summary>
        /// 5：4 参真值表全组合（16 行）+ 源码锁（∞ 只在 Core 纯函数里；宿主零字面量；清理链两处仍在）。
        /// </summary>
        [Fact]
        public void BindDurationToToggle_TruthTable()
        {
            foreach (bool hasDuration in new[] { false, true })
            {
                foreach (bool openable in new[] { false, true })
                {
                    foreach (bool self in new[] { false, true })
                    {
                        float got = SkillToggleRules.BindDurationToToggle(hasDuration, openable, self, 7.5f);
                        float want = (!hasDuration && openable && self) ? float.PositiveInfinity : 7.5f;
                        Assert.Equal(want, got);
                    }
                }
            }

            // 源码锁①：∞ 只在单源纯函数（宿主零 `float.PositiveInfinity`，禁内联三目）。
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Equal(0, CountOf(executor, "float.PositiveInfinity"));
            Assert.Equal(1, CountOf(executor, "SkillToggleRules.BindDurationToToggle("));
            string toggleRules = ReadSource("src", "Core", "SkillToggleRules.cs");
            Assert.Equal(1, CountOf(toggleRules, "return float.PositiveInfinity;"));

            // 源码锁②：HasDuration 定义 1 处、读取 1 处（执行端）。
            string plan = ReadSource("src", "Core", "SkillPrimitivePlan.cs");
            Assert.Equal(1, CountOf(plan, "public bool HasDuration"));
            Assert.Equal(1, CountOf(executor, "p.HasDuration"));

            // 源码锁③：退出清理链仍在（∞ 条目不会残留）。
            // M3 起摘除口径收口到 helper RemoveToggleOwnedState（前缀摘除全仓 1 处）。
            // 片 4c-3③：调用点 3 = 手动关断 + 强制退出 + 域/钩子条目结束的统一清理链（CleanupSkillOwnedState）。
            string system = ReadSource("src", "SkillSystem.cs");
            Assert.Equal(1, CountOf(system, "RemoveBySourcePrefix(SkillToggleRules.BuffSourcePrefix("));
            Assert.Equal(3, CountOf(system, "RemoveToggleOwnedState(player, soul, skillId)"));
        }

        // ============================================================================================
        // 夹具 / 单源复现
        // ============================================================================================

        /// <summary>宿主 dur 三目（未写 duration 时 = 缺省 10 秒；本文件只用「非 reactive_window」这一档）。</summary>
        private static float Fallback(PayloadPlan p)
        {
            return p.Duration > 0f ? p.Duration : SkillEntityParamKeys.DefaultShieldDurationSeconds;
        }

        private static bool Openable(SkillPrimitivePlan plan)
        {
            SkillDefToggleV3 toggle = plan.Extras != null ? plan.Extras.Toggle : null;
            SkillToggleSpec spec = toggle != null ? SkillToggleRules.ToConfig(toggle) : null;
            return spec != null && spec.Openable;
        }

        private static SkillPrimitivePlan Compile(SkillDefV3 def)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "定义编译失败：" + error);
            Assert.NotNull(plan);
            Assert.Single(plan.Payloads);
            return plan;
        }

        private static SkillDefV3 ToggleBuffDef(string id, string duration, bool withToggle = true)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = id,
                WuhunId = "W01",
                School = "强攻",
                Name = "常驻",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Payloads = new List<SkillDefPayloadV3>()
            };
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            payload.Params["stat"] = "damage_pct";
            payload.Params["value"] = "20";
            if (duration != null) payload.Params["duration"] = duration;
            def.Payloads.Add(payload);
            if (withToggle)
            {
                def.Toggle = new SkillDefToggleV3
                {
                    Enabled = true,
                    DrainPerSec = 2f,
                    DrainResource = SkillResourceKind.Spirit,
                    MaxDuration = 0f,
                    OffCdRatio = 0.5f
                };
            }
            return def;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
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
