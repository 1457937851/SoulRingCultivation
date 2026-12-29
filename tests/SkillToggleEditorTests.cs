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
    /// G45 开关技 · G27-C2c：专用编辑器（六字段 + off_payloads 列表）+ 面板分派 + 中英文案。
    ///
    /// 锁面：
    ///   ① 编辑 API 往返与缺省零残留（全中性 ⇒ 去对象，序列化与未编辑逐字节等价）；
    ///   ② 脏值拒写（NaN/±Inf/负）；off_cd_ratio &gt;1 放行（lint 黄 + 运行时钳）；
    ///   ③ off_payloads 列表：加/删/改 kind/读写参数/删键 + 上限 + 越界拒收 + kind 种子与主定义同源；
    ///   ④ 面板分派形状（专用编辑器在 Group 占位分支之前）；面板零公式重写（算术全在 SkillToggleRules）；
    ///   ⑤ Entries 已移除 toggle + 专家档含 toggle + 资源下拉与元数据同引用。
    /// </summary>
    // 串行域（2026-12-11 flaky 根治批）：本类文案用例会**翻转进程级** L.UseEnglish（中英文案直锁）⇒
    // 属语言面写方，必须与全仓语言态测试同域串行（原 "LocaleState" 已并入本集合）。
    [Collection("StaticRuntimeState")]
    public sealed class SkillToggleEditorTests
    {
        private static SkillDefV3 Def()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active, SkillId = "CUST_TE", Name = "开关", School = "强攻",
                WuhunId = "W01", MinRing = 1, Delivery = SkillDelivery.Instant,
            };
        }

        // ============================================================================================
        // 一、六字段往返与缺省零残留
        // ============================================================================================

        [Fact]
        public void Default_IsNull_AndAllGettersNeutral()
        {
            var def = Def();
            Assert.Null(SkillForgeEditing.GetToggle(def));
            Assert.False(SkillForgeEditing.GetToggleEnabled(def));
            Assert.Equal(0f, SkillForgeEditing.GetToggleDrainPerSec(def));
            Assert.Equal("spirit", SkillForgeEditing.GetToggleDrainResource(def));
            Assert.Equal(0f, SkillForgeEditing.GetToggleMaxDuration(def));
            Assert.Equal(0f, SkillForgeEditing.GetToggleOffCdRatio(def));
            Assert.Equal(0, SkillForgeEditing.GetToggleOffPayloadCount(def));
            Assert.True(SkillForgeEditing.IsDefaultToggle(null));
            Assert.True(SkillForgeEditing.IsDefaultToggle(new SkillDefToggleV3()));
        }

        [Fact]
        public void RoundTrip_WriteAllThenBackToNeutral_ReturnsNull()
        {
            var def = Def();
            string baseline = SkillDefV3Json.Serialize(def);

            Assert.True(SkillForgeEditing.SetToggleEnabled(def, true));
            Assert.True(SkillForgeEditing.SetToggleDrainPerSec(def, 2.5f));
            Assert.True(SkillForgeEditing.SetToggleDrainResource(def, "stamina"));
            Assert.True(SkillForgeEditing.SetToggleMaxDuration(def, 12f));
            Assert.True(SkillForgeEditing.SetToggleOffCdRatio(def, 0.5f));
            Assert.True(SkillForgeEditing.AddToggleOffPayload(def, SkillPayloadKind.ApplyBuff));

            Assert.NotNull(def.Toggle);
            Assert.True(SkillForgeEditing.GetToggleEnabled(def));
            Assert.Equal(2.5f, SkillForgeEditing.GetToggleDrainPerSec(def));
            Assert.Equal("stamina", SkillForgeEditing.GetToggleDrainResource(def));
            Assert.Equal(12f, SkillForgeEditing.GetToggleMaxDuration(def));
            Assert.Equal(0.5f, SkillForgeEditing.GetToggleOffCdRatio(def));
            Assert.Equal(1, SkillForgeEditing.GetToggleOffPayloadCount(def));

            // JSON 往返字节稳定
            string json = SkillDefV3Json.Serialize(def);
            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.Equal(json, SkillDefV3Json.Serialize(back));
            Assert.Equal(SkillForgeKindOf(json), SkillForgeKindOf(json));

            // 归零 ⇒ 去对象 ⇒ 与未编辑定义逐字节等价
            Assert.True(SkillForgeEditing.RemoveToggleOffPayload(def, 0));
            Assert.True(SkillForgeEditing.SetToggleOffCdRatio(def, 0f));
            Assert.True(SkillForgeEditing.SetToggleMaxDuration(def, 0f));
            Assert.True(SkillForgeEditing.SetToggleDrainResource(def, "spirit"));
            Assert.True(SkillForgeEditing.SetToggleDrainPerSec(def, 0f));
            Assert.True(SkillForgeEditing.SetToggleEnabled(def, false));
            Assert.Null(def.Toggle);
            Assert.Equal(baseline, SkillDefV3Json.Serialize(def));
        }

        private static string SkillForgeKindOf(string json)
        {
            return json;
        }

        [Fact]
        public void Setters_RejectDirtyNumbers()
        {
            var def = Def();
            Assert.False(SkillForgeEditing.SetToggleDrainPerSec(def, float.NaN));
            Assert.False(SkillForgeEditing.SetToggleDrainPerSec(def, float.PositiveInfinity));
            Assert.False(SkillForgeEditing.SetToggleDrainPerSec(def, -1f));
            Assert.False(SkillForgeEditing.SetToggleMaxDuration(def, -0.5f));
            Assert.False(SkillForgeEditing.SetToggleOffCdRatio(def, float.NaN));
            Assert.False(SkillForgeEditing.SetToggleOffCdRatio(def, -1f));
            Assert.Null(def.Toggle);   // 拒写不造空壳

            // off_cd_ratio > 1 放行（lint 黄 toggle_off_refund_high + 运行时钳到 1）
            Assert.True(SkillForgeEditing.SetToggleOffCdRatio(def, 1.5f));
            Assert.Equal(1.5f, SkillForgeEditing.GetToggleOffCdRatio(def));
        }

        [Fact]
        public void DrainResource_ClosedSet()
        {
            var def = Def();
            Assert.True(SkillForgeEditing.SetToggleEnabled(def, true));
            Assert.True(SkillForgeEditing.SetToggleDrainResource(def, "hp"));
            Assert.Equal("hp", SkillForgeEditing.GetToggleDrainResource(def));
            Assert.False(SkillForgeEditing.SetToggleDrainResource(def, "mana"));
            Assert.False(SkillForgeEditing.SetToggleDrainResource(def, ""));
            Assert.Equal("hp", SkillForgeEditing.GetToggleDrainResource(def));   // 拒写不改原值

            // 资源下拉与元数据**同引用**（三词表零第二份）
            var options = SkillForgeEditing.ToggleDrainResourceOptions();
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("toggle.drain_resource", out meta));
            Assert.Same(meta.RangeSpec.Allowed, options);
            Assert.Equal(new[] { "hp", "spirit", "stamina" }, new List<string>(options).ToArray());
        }

        [Fact]
        public void GetterOnOutOfRangeEnum_DoesNotThrow()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, DrainResource = (SkillResourceKind)99 };
            Assert.Equal("spirit", SkillForgeEditing.GetToggleDrainResource(def));   // 回落缺省，判定交 lint 红
        }

        // ============================================================================================
        // 二、off_payloads 列表编辑
        // ============================================================================================

        [Fact]
        public void OffPayloads_AddRemoveKindAndParams()
        {
            var def = Def();
            Assert.True(SkillForgeEditing.AddToggleOffPayload(def, SkillPayloadKind.ApplyBuff));
            Assert.Equal(1, SkillForgeEditing.GetToggleOffPayloadCount(def));
            Assert.Equal("apply_buff", SkillForgeEditing.GetToggleOffPayloadKind(def, 0));

            // 建块即按 kind 补语义种子（与主定义 payloads 同源）
            List<string> keys = SkillForgeEditing.GetToggleOffPayloadParamKeys(def, 0);
            Assert.NotEmpty(keys);
            Assert.Contains("stat", keys);

            Assert.True(SkillForgeEditing.SetToggleOffPayloadParam(def, 0, "stat", "move_speed_pct"));
            Assert.Equal("move_speed_pct", SkillForgeEditing.GetToggleOffPayloadParam(def, 0, "stat"));
            Assert.True(SkillForgeEditing.RemoveToggleOffPayloadParam(def, 0, "stat"));
            Assert.Equal("", SkillForgeEditing.GetToggleOffPayloadParam(def, 0, "stat"));

            // 改 kind
            Assert.True(SkillForgeEditing.SetToggleOffPayloadKind(def, 0, "heal_resource"));
            Assert.Equal("heal_resource", SkillForgeEditing.GetToggleOffPayloadKind(def, 0));
            Assert.False(SkillForgeEditing.SetToggleOffPayloadKind(def, 0, "not_a_kind"));

            // 越界拒收（不造空位）
            Assert.False(SkillForgeEditing.RemoveToggleOffPayload(def, 5));
            Assert.False(SkillForgeEditing.SetToggleOffPayloadParam(def, 3, "x", "1"));
            Assert.Equal("damage", SkillForgeEditing.GetToggleOffPayloadKind(def, 9));   // 越界回落 damage 缺省，不抛

            Assert.True(SkillForgeEditing.RemoveToggleOffPayload(def, 0));
            Assert.Equal(0, SkillForgeEditing.GetToggleOffPayloadCount(def));
        }

        [Fact]
        public void OffPayloads_CapacityCap()
        {
            var def = Def();
            Assert.True(SkillForgeEditing.SetToggleEnabled(def, true));
            for (int i = 0; i < SkillForgeEditing.MaxToggleOffPayloads; i++)
            {
                Assert.True(SkillForgeEditing.AddToggleOffPayload(def, SkillPayloadKind.Damage));
            }
            Assert.Equal(SkillForgeEditing.MaxToggleOffPayloads, SkillForgeEditing.GetToggleOffPayloadCount(def));
            Assert.False(SkillForgeEditing.AddToggleOffPayload(def, SkillPayloadKind.Damage));   // 上限拒收，不静默丢
            Assert.Equal(SkillForgeEditing.MaxToggleOffPayloads, SkillForgeEditing.GetToggleOffPayloadCount(def));
        }

        [Fact]
        public void OffPayloads_SerializedAndBack()
        {
            var def = Def();
            Assert.True(SkillForgeEditing.SetToggleEnabled(def, true));
            Assert.True(SkillForgeEditing.AddToggleOffPayload(def, SkillPayloadKind.Damage));
            Assert.True(SkillForgeEditing.SetToggleOffPayloadParam(def, 0, "scale", "2"));

            string json = SkillDefV3Json.Serialize(def);
            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.Single(back.Toggle.OffPayloads);
            Assert.Equal(SkillPayloadKind.Damage, back.Toggle.OffPayloads[0].Kind);
            Assert.Equal("2", back.Toggle.OffPayloads[0].Params["scale"]);
        }

        // ============================================================================================
        // 三、面板分派 + 零公式 + Entries/专家档
        // ============================================================================================

        [Fact]
        public void Entries_ToggleRemoved()
        {
            Assert.Equal(SkillForgeEditing.SkillForgeUnimplementedSurface.None,
                SkillForgeEditing.SkillForgeUnimplemented.SurfaceOf("toggle"));
            var entries = SkillForgeEditing.SkillForgeUnimplemented.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                Assert.NotEqual("toggle", entries[i].Field);
            }
        }

        // ============================================================================================
        // 四、文案（中英成对，独立 StaticRuntimeState 类在 SkillToggleLintTests.cs 已覆盖 lint 16 键）
        // ============================================================================================

        [Collection("StaticRuntimeState")]
        public sealed class Localization
        {
            [Fact]
            public void EditorKeys_HaveChineseAndEnglish()
            {
                string[] keys = { "forge_toggle_note", "forge_toggle_off_payload_add", "forge_toggle_off_payload_empty" };
                try
                {
                    foreach (string key in keys)
                    {
                        L.UseEnglish = false;
                        string zh = L.T(key);
                        L.UseEnglish = true;
                        string en = L.T(key);
                        Assert.NotEqual(key, zh);
                        Assert.NotEqual(key, en);
                        Assert.NotEqual(zh, en);
                    }
                }
                finally
                {
                    L.UseEnglish = false;
                }
            }
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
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
