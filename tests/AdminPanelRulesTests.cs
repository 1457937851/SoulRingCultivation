using System.Collections.Generic;
using Xunit;

namespace DouluoDalu.Tests
{
    // 工单 02：服主管理面板纯规则（门禁判定 / 目标解析 / 输入解析 / 清技匹配）离线测试。
    // 本类读 SkillSlotRules.MaxSlots（TryParseSkillCount 域界）——与注入 ConfiguredMaxSlots 的类
    // （MaxRingsParameterizationTests 等）同放 StaticRuntimeState collection 串行，杜绝跨类并行读到注入残留的假红窗口
    // （M-1：曾与注入方并行竞态，TryParseSkillCount("9") 两次读 MaxSlots 中值被改→瞬时假红）。
    [Collection("StaticRuntimeState")]
    public sealed class AdminPanelRulesTests
    {
        // ---------- 门禁判定（RegisterAdminCheat 同源：devcommands 开 + 单人/房主端） ----------

        [Fact]
        public void AdminGate_EntryVisible_DefaultDevCommandsOff_IsHidden()
        {
            // 「门禁默认关」：devcommands 未开（Valheim 默认）→ 入口不可见（即使单人/房主端）
            Assert.False(AdminPanelRules.EntryVisible(false, true));
            Assert.False(AdminPanelRules.EntryVisible(false, false));
        }

        [Fact]
        public void AdminGate_EntryVisible_ClientIsNeverVisible()
        {
            // 联机客户端（非房主）：devcommands 开了也看不到入口
            Assert.False(AdminPanelRules.EntryVisible(true, false));
            Assert.False(AdminPanelRules.EntryVisible(false, false));
        }

        [Fact]
        public void AdminGate_EntryVisible_HostWithDevCommands_IsVisible()
        {
            // 单人/房主端 + devcommands 开 → 可见（「开启后可见」验收链路）
            Assert.True(AdminPanelRules.EntryVisible(true, true));
        }

        [Fact]
        public void AdminGate_CanExecute_ReportsDenialReason()
        {
            Assert.False(AdminPanelRules.CanExecute(false, true, out string reasonDev));
            Assert.Contains("devcommands", reasonDev);
            Assert.False(AdminPanelRules.CanExecute(true, false, out string reasonServer));
            Assert.Contains("权限不足", reasonServer);
            Assert.True(AdminPanelRules.CanExecute(true, true, out string reasonOk));
            Assert.Equal("", reasonOk);
        }

        // ---------- 目标解析（阶段2：本机/远程路由判定；远程经协议执行） ----------

        [Fact]
        public void AdminPanelRules_Target_AuditTargetOf_SelfAndEmptyMapToSelf()
        {
            Assert.Equal("(self)", AdminPanelRules.AuditTargetOf("", "尘"));
            Assert.Equal("(self)", AdminPanelRules.AuditTargetOf(null, "尘"));
            Assert.Equal("(self)", AdminPanelRules.AuditTargetOf("   ", "尘"));
            Assert.Equal("(self)", AdminPanelRules.AuditTargetOf("尘", "尘"));
        }

        [Fact]
        public void AdminPanelRules_Target_AuditTargetOf_RemoteIsMarkedRemote()
        {
            Assert.Equal("remote:朋友A", AdminPanelRules.AuditTargetOf("朋友A", "尘"));
        }

        [Fact]
        public void AdminPanelRules_Target_TargetExecutableLocally_RemoteRoutesViaProtocol()
        {
            // 阶段2（尘拍板）：false 只表示「非本机 → 走远程协议」，不再等于「不可执行」
            Assert.True(AdminPanelRules.TargetExecutableLocally("", "尘"));
            Assert.True(AdminPanelRules.TargetExecutableLocally("尘", "尘"));
            Assert.False(AdminPanelRules.TargetExecutableLocally("朋友A", "尘"));
        }

        [Fact]
        public void AdminPanelRules_Target_RemoteDenialReason_NamesTarget()
        {
            // 阶段2 新口径（旧「13/14 单」占位作废）
            string reason = AdminPanelRules.RemoteDenialReason("朋友A");
            Assert.Contains("朋友A", reason);
            Assert.Contains("仅在线", reason);
            Assert.Contains("仅房主可远程操作", reason);
            Assert.DoesNotContain("13/14", reason);
        }

        // ---------- 加环年份解析（失败不产出静默合法值） ----------

        [Fact]
        public void AdminPanelRules_Year_ParseValidDomain()
        {
            Assert.True(AdminPanelRules.TryParseYear("100", out int low, out string _));
            Assert.Equal(100, low);
            Assert.True(AdminPanelRules.TryParseYear("999999", out int high, out string _));
            Assert.Equal(999999, high);
            Assert.True(AdminPanelRules.TryParseYear(" 50000 ", out int mid, out string _));
            Assert.Equal(50000, mid);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        [InlineData("abc")]
        [InlineData("99")]
        [InlineData("1000000")]
        [InlineData("-500")]
        public void AdminPanelRules_Year_InvalidInput_IsRejectedWithError(string raw)
        {
            Assert.False(AdminPanelRules.TryParseYear(raw, out int year, out string error));
            Assert.Equal(0, year);
            Assert.False(string.IsNullOrEmpty(error));
        }

        // ---------- 加技数量解析 ----------

        [Fact]
        public void AdminPanelRules_SkillCount_ParseValidDomain()
        {
            Assert.True(AdminPanelRules.TryParseSkillCount("1", out int one, out string _));
            Assert.Equal(1, one);
            Assert.True(AdminPanelRules.TryParseSkillCount(SkillSlotRules.MaxSlots.ToString(), out int max, out string _));
            Assert.Equal(SkillSlotRules.MaxSlots, max);
        }

        [Theory]
        [InlineData("")]
        [InlineData("  ")]
        [InlineData("0")]
        [InlineData("-3")]
        [InlineData("10")]  // > MaxSlots(默认 9)
        [InlineData("x")]
        public void AdminPanelRules_SkillCount_InvalidInput_IsRejectedWithError(string raw)
        {
            Assert.False(AdminPanelRules.TryParseSkillCount(raw, out int count, out string error));
            Assert.Equal(0, count);
            Assert.False(string.IsNullOrEmpty(error));
        }

        // ---------- 清技·按技能：确定性匹配 + 记录往返无损 ----------

        private static SkillRefRecord Skill(string wuhun, string id, string name, string type, int slot, int order, int ringYear)
        {
            return new SkillRefRecord
            {
                WuhunId = wuhun, SkillId = id, Name = name, Type = type, Slot = slot,
                Order = order, RingYear = ringYear, Element = "", AffixCount = 1, Prefix = "", DefHash = ""
            };
        }

        private static string CsvOf(params SkillRefRecord[] skills)
        {
            return SoulSaveCodec.EncodeSkills(new List<SkillRefRecord>(skills));
        }

        [Fact]
        public void AdminPanelRules_RemoveSkill_ExactNameMatch_RemovesOnlyThatEntry()
        {
            string csv = CsvOf(
                Skill("W01", "W01_A01", "破甲刺", "active", 1, 1, 1000),
                Skill("W01", "W01_A02", "疾风斩", "active", 2, 2, 2000),
                Skill("W01", "W01_A03", "裂地击", "active", 3, 3, 3000));

            Assert.True(AdminPanelRules.TryRemoveSkillByQuery(csv, "疾风斩", out string newCsv, out string removed, out string error));
            Assert.Equal("疾风斩", removed);
            Assert.Null(error);
            var rest = SoulSaveCodec.DecodeSkills(newCsv);
            Assert.Equal(2, rest.Count);
            Assert.Equal("破甲刺", rest[0].Name);
            Assert.Equal("裂地击", rest[1].Name);
        }

        [Fact]
        public void AdminPanelRules_RemoveSkill_ByIdAndCaseInsensitiveAndContains()
        {
            string csv = CsvOf(Skill("W01", "W01_A01", "破甲刺", "active", 1, 1, 1000));
            Assert.True(AdminPanelRules.TryRemoveSkillByQuery(csv, "w01_a01", out string byId, out string removedId, out string _));
            Assert.Equal("破甲刺", removedId);
            Assert.Equal("", byId);

            string csv2 = CsvOf(Skill("W01", "W01_A02", "疾风斩", "active", 2, 2, 2000));
            Assert.True(AdminPanelRules.TryRemoveSkillByQuery(csv2, "风斩", out string byContains, out string removed2, out string _));
            Assert.Equal("疾风斩", removed2);
            Assert.Equal("", byContains);
        }

        [Fact]
        public void AdminPanelRules_RemoveSkill_RoundTrip_PreservesOtherRecords()
        {
            var records = new[]
            {
                Skill("W01", "W01_A01", "破甲刺", "active", 1, 1, 1000),
                Skill("W01", "W01_A02", "疾风斩", "active", 2, 2, 2000),
                Skill("W01", "W01_A03", "裂地击", "passive", 3, 3, 3000)
            };
            records[1].Element = "flame";
            records[1].AffixCount = 2;
            string csv = CsvOf(records);

            Assert.True(AdminPanelRules.TryRemoveSkillByQuery(csv, "疾风斩", out string newCsv, out _, out _));
            var rest = SoulSaveCodec.DecodeSkills(newCsv);
            Assert.Equal(2, rest.Count);
            // 未移除记录逐字段无损（含 Element/AffixCount 特殊值）
            Assert.Equal("W01_A01", rest[0].SkillId);
            Assert.Equal("破甲刺", rest[0].Name);
            Assert.Equal(1, rest[0].Order);
            Assert.Equal(1000, rest[0].RingYear);
            Assert.Equal("W01_A03", rest[1].SkillId);
            Assert.Equal("passive", rest[1].Type);
            Assert.Equal(3, rest[1].Order);
            Assert.Equal(3000, rest[1].RingYear);
        }

        [Fact]
        public void AdminPanelRules_RemoveSkill_NotFoundOrEmpty_IsRejectedWithError()
        {
            string csv = CsvOf(Skill("W01", "W01_A01", "破甲刺", "active", 1, 1, 1000));
            Assert.False(AdminPanelRules.TryRemoveSkillByQuery(csv, "不存在", out string unchanged, out string removed, out string error));
            Assert.Equal(csv, unchanged);
            Assert.Null(removed);
            Assert.Contains("未找到", error);

            Assert.False(AdminPanelRules.TryRemoveSkillByQuery("", "破甲刺", out string emptyCsv, out _, out string error2));
            Assert.Equal("", emptyCsv);
            Assert.Contains("无已学魂技", error2);

            Assert.False(AdminPanelRules.TryRemoveSkillByQuery(csv, "  ", out _, out _, out string error3));
            Assert.Contains("为空", error3);
        }

        // ---------- major-1：带词缀魂技（Prefix+Name 显示名）必须可移除 ----------

        private static SkillRefRecord PrefixedSkill(string name, string prefix, string skillId)
        {
            var r = Skill("W01", skillId, name, "active", 1, 1, 1000);
            r.Prefix = prefix;
            return r;
        }

        [Fact]
        public void AdminPanelRules_RemoveSkill_PrefixedDisplayName_IsRemovable()
        {
            // 词缀非空是常态（SkillSystem 注释即「烈焰·剑气斩」示例）；旧实现只比 Name/SkillId 永久匹配不上
            string csv = CsvOf(
                PrefixedSkill("剑气斩", "烈焰·", "W01_A01"),
                Skill("W01", "W01_A02", "疾风斩", "active", 2, 2, 2000));

            Assert.True(AdminPanelRules.TryRemoveSkillByQuery(csv, "烈焰·剑气斩", out string newCsv, out string removed, out string error));
            Assert.Equal("剑气斩", removed);
            Assert.Null(error);
            var rest = SoulSaveCodec.DecodeSkills(newCsv);
            Assert.Single(rest);
            Assert.Equal("疾风斩", rest[0].Name);
        }

        [Fact]
        public void AdminPanelRules_RemoveSkill_PrefixedRecord_ByIdStillWorks()
        {
            // 面板传身份键（major-1 修法②）路径也必须命中
            string csv = CsvOf(PrefixedSkill("剑气斩", "烈焰·", "W01_A01"));
            Assert.True(AdminPanelRules.TryRemoveSkillByQuery(csv, "W01_A01", out string newCsv, out string removed, out string _));
            Assert.Equal("剑气斩", removed);
            Assert.Equal("", newCsv);
        }

        [Fact]
        public void AdminPanelRules_RemoveSkill_PrefixedRecord_RoundTrip_PreservesPrefix()
        {
            string csv = CsvOf(
                PrefixedSkill("剑气斩", "烈焰·", "W01_A01"),
                PrefixedSkill("破甲刺", "寒霜·", "W01_A02"));
            Assert.True(AdminPanelRules.TryRemoveSkillByQuery(csv, "烈焰·剑气斩", out string newCsv, out _, out _));
            var rest = SoulSaveCodec.DecodeSkills(newCsv);
            Assert.Single(rest);
            Assert.Equal("寒霜·", rest[0].Prefix);
            Assert.Equal("破甲刺", rest[0].Name);
            Assert.Equal("W01_A02", rest[0].SkillId);
        }

        [Fact]
        public void AdminPanelRules_RemoveSkill_PrefixedContainsTier_IsRemovable()
        {
            string csv = CsvOf(PrefixedSkill("剑气斩", "烈焰·", "W01_A01"));
            Assert.True(AdminPanelRules.TryRemoveSkillByQuery(csv, "剑气", out string newCsv, out string removed, out string _));
            Assert.Equal("剑气斩", removed);
            Assert.Equal("", newCsv);
        }
    }
}
