using System;
using System.Collections.Generic;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 四张 |-CSV 的跨表静态门禁测试：行数、主键、外键、范围、档位、冲突、音频、重名
    public sealed class FourCsvValidatorTests
    {
        [Fact]
        public void Validate_AcceptsFullLegalFixture()
        {
            var report = Run(Legal());
            Assert.True(report.IsValid, report.ToReport());
            Assert.Equal(56, report.WuhunCount);
            Assert.Equal(505, report.ActiveCount);
            Assert.Equal(504, report.PassiveCount);
            Assert.Equal(1009, report.PresentationCount);
        }

        [Fact]
        public void Validate_RejectsUtf8Bom_OnEitherStringOrBytePaths()
        {
            var byText = Legal();
            byText.WuhunText = "\uFEFF" + byText.WuhunText;
            AssertRejected(Run(byText), "BOM");

            var byBytes = FourCsvSourceData.FromBytes(
                WithBom(SkillV2Fixture.WuhunCsv()),
                Bytes(SkillV2Fixture.ActiveCsv()),
                Bytes(SkillV2Fixture.PassiveCsv()),
                Bytes(SkillV2Fixture.PresentationCsv()));
            AssertRejected(Run(byBytes), "BOM");
        }

        [Fact]
        public void Validate_RejectsCrlfLineEndings()
        {
            var data = Legal();
            data.ActiveText = data.ActiveText.Replace("\n", "\r\n");
            AssertRejected(Run(data), "CR");
        }

        [Fact]
        public void Validate_RejectsColumnDrift_CausedByLegacyColumnsComingBack()
        {
            var data = Legal();
            data.ActiveText = SetColumn(data.ActiveText, "W01_A01", 16, "orbit_weapon_volley|extra"); // 变成 18 列
            AssertRejected(Run(data), "列");
        }

        [Fact]
        public void Validate_RejectsW09InWuhunTable()
        {
            var data = Legal();
            data.WuhunText = AddRow(data.WuhunText, "W09|weapon|废案剑||0|1.00|1.00|||||||");
            AssertRejected(Run(data), "W09");
        }

        [Fact]
        public void Validate_RejectsMissingW22FoodSoul()
        {
            var data = Legal();
            data.WuhunText = DropRow(data.WuhunText, "W22");
            AssertRejected(Run(data), "W22");
        }

        [Fact]
        public void Validate_RejectsTwoHandedGrowthDrift()
        {
            var data = Legal();
            data.WuhunText = SetColumn(data.WuhunText, "W19", 6, "1.20");
            AssertRejected(Run(data), "1.25");
        }

        [Fact]
        public void Validate_RejectsDuplicateSkillId()
        {
            var data = Legal();
            data.ActiveText = SetColumn(data.ActiveText, "W01_A02", 0, "W01_A01");
            AssertRejected(Run(data), "重复");
        }

        [Fact]
        public void Validate_RejectsEmptySchool()
        {
            var data = Legal();
            data.ActiveText = SetColumn(data.ActiveText, "W01_A01", 3, "");
            AssertRejected(Run(data), "school");
        }

        [Fact]
        public void Validate_RejectsNonPositiveAndOutOfRangeCd()
        {
            var zero = Legal();
            zero.ActiveText = SetColumn(zero.ActiveText, "W01_A01", 7, "0");
            AssertRejected(Run(zero), "cd");

            var tooBig = Legal();
            tooBig.ActiveText = SetColumn(tooBig.ActiveText, "W01_A01", 7, "45");
            AssertRejected(Run(tooBig), "cd");
        }

        // ADR-0007 4 档窗口按技能自身属性定档，不按槽号硬绑定：
        // 引导技可以落在 2 槽，非引导 3 档大招也可以落在 9 槽。
        [Fact]
        public void Validate_AcceptsChannelHoldInSlotTwo()
        {
            var data = Legal();
            data.ActiveText = SetColumn(data.ActiveText, "W01_A02", 7, "20");   // cd
            data.ActiveText = SetColumn(data.ActiveText, "W01_A02", 8, "10");   // 起手耗魂
            data.ActiveText = SetColumn(data.ActiveText, "W01_A02", 9, "10");   // 每秒耗魂
            data.ActiveText = SetColumn(data.ActiveText, "W01_A02", 10, "1.0"); // 每段 dmg_scale
            data.ActiveText = SetColumn(data.ActiveText, "W01_A02", 13, "channel_hold");
            data.ActiveText = SetColumn(data.ActiveText, "W01_A02", 14, "duration=2.5");

            var report = Run(data);
            Assert.True(report.IsValid, report.ToReport());
        }

        [Fact]
        public void Validate_AcceptsNonChannelTierThreeBigMoveInSlotNine()
        {
            var data = Legal();
            data.ActiveText = SetColumn(data.ActiveText, "W01_A09", 7, "25");   // cd 22-30
            data.ActiveText = SetColumn(data.ActiveText, "W01_A09", 8, "40");   // 耗魂 35-45
            data.ActiveText = SetColumn(data.ActiveText, "W01_A09", 10, "3.2"); // dmg_scale 3.0-3.6

            var report = Run(data);
            Assert.True(report.IsValid, report.ToReport());
        }

        [Fact]
        public void Validate_RejectsCrossTierParameterMix()
        {
            // cd 取 1 档（6 秒）、耗魂取 3 档（45）：跨档乱配必须拒绝
            var data = Legal();
            data.ActiveText = SetColumn(data.ActiveText, "W01_A01", 7, "6");
            data.ActiveText = SetColumn(data.ActiveText, "W01_A01", 8, "45");

            var report = Run(data);
            AssertRejected(report, "未命中 ADR-0007");
            AssertRejected(report, "cd");
            AssertRejected(report, "spirit_cost");
        }

        [Fact]
        public void Validate_RejectsDmgScaleOutsideEveryTierWindow()
        {
            var data = Legal();
            data.ActiveText = SetColumn(data.ActiveText, "W01_A01", 10, "9.0");
            AssertRejected(Run(data), "dmg_scale");
        }

        [Fact]
        public void Validate_RejectsChannelHoldOutsideTierFour()
        {
            // 引导技每秒耗魂必须 8-12
            var weak = Legal();
            weak.ActiveText = SetColumn(weak.ActiveText, "W01_A07", 9, "3");
            AssertRejected(Run(weak), "spirit_drain_per_sec");

            // 引导技 cd 必须 20-25，不允许贴到 3 档大招的 30 秒
            var tooSlow = Legal();
            tooSlow.ActiveText = SetColumn(tooSlow.ActiveText, "W01_A07", 7, "30");
            AssertRejected(Run(tooSlow), "cd");
        }

        [Fact]
        public void Validate_RejectsSpiritCostOutOfNonChannelTierWindows()
        {
            var data = Legal();
            data.ActiveText = SetColumn(data.ActiveText, "W01_A09", 8, "1");
            AssertRejected(Run(data), "spirit_cost");
        }

        [Fact]
        public void Validate_RejectsSpiritDrainOnNonChannelSkill()
        {
            var data = Legal();
            data.ActiveText = SetColumn(data.ActiveText, "W01_A01", 9, "5");
            AssertRejected(Run(data), "spirit_drain_per_sec");
        }

        [Fact]
        public void Validate_RejectsAllyDamageShareHandlerConflict()
        {
            var data = Legal();
            data.ActiveText = SetColumn(data.ActiveText, "W18_A05", 16, "spawn_obstacle");
            AssertRejected(Run(data), "ally_damage_share");
        }

        [Fact]
        public void Validate_RejectsAllyDamageShareParamMismatch()
        {
            var data = Legal();
            data.ActiveText = SetColumn(data.ActiveText, "W18_A05", 15, "ally_damage_share:ratio=0.35,radius=10");
            AssertRejected(Run(data), "radius");
        }

        [Fact]
        public void Validate_RejectsAllyDamageSharePayloadWithRetainedHandler()
        {
            // 模块组装化批 B5b：`special_handler=ally_damage_share` 已硬退役 ⇒ 旧「只写钩子不写载荷」那条矛盾
            // 不复存在；冲突方向反转成「载荷声明了分摊，却又挂了留存钩子」（两个处理器重复接管）⇒ 仍然必拒。
            var data = Legal();
            data.ActiveText = SetColumn(data.ActiveText, "W18_A05", 16, "conjure_food");
            AssertRejected(Run(data), "ally_damage_share");
        }

        [Fact]
        public void Validate_RetiredBattleHandler_IsRejectedNotTombstoned()
        {
            // 退役批 R4b 墓碑摘空口径：CSV 22 行已真改清空 ⇒ 再写回退役钩子（此处 ally_damage_share）
            // **不再有任何警告容忍**，直接是解析硬错（表级校验失败）。
            var data = Legal();
            data.ActiveText = SetColumn(data.ActiveText, "W01_A01", 16, "ally_damage_share");
            FourCsvValidationReport report = Run(data);
            Assert.False(report.IsValid);
            Assert.Contains(report.Errors, e => e.Contains("special_handler"));
        }

        [Fact]
        public void Validate_RejectsPresentationMissingRow_AndOrphanRow()
        {
            var missing = Legal();
            missing.PresentationText = DropRow(missing.PresentationText, "W01_A01");
            AssertRejected(Run(missing), "W01_A01");

            var orphan = Legal();
            orphan.PresentationText = AddRow(orphan.PresentationText, "W99_A01|swing|desc|sfx_sword_hit|1|1|vfx|#FFFFFF|1");
            AssertRejected(Run(orphan), "W99_A01");
        }

        [Fact]
        public void Validate_RejectsMissingWavAsset()
        {
            var keys = SkillV2Fixture.WavKeys();
            keys.Remove("sword_wave.wav");
            AssertRejected(Run(Legal(), FourCsvValidatorOptions.Full(keys)), ".wav");
        }

        [Fact]
        public void Validate_RejectsB18SkillNameClonedFromB01()
        {
            var active = Legal();
            active.ActiveText = SetColumn(active.ActiveText, "B18_A01", 4, "B01主动1");
            AssertRejected(Run(active), "重复");

            var passive = Legal();
            passive.PassiveText = SetColumn(passive.PassiveText, "B28_P03", 3, "B15被动3");
            AssertRejected(Run(passive), "重复");
        }

        [Fact]
        public void Validate_RejectsMissingWuhunSlotCoverage()
        {
            var data = Legal();
            data.ActiveText = DropRow(data.ActiveText, "B28_A09");
            AssertRejected(Run(data), "B28");
        }

        [Fact]
        public void Validate_RejectsTrueBodyLinkRegression()
        {
            var data = Legal();
            for (int slot = 7; slot <= 9; slot++)
            {
                string id = "S01_P" + slot.ToString("00");
                data.PassiveText = SetColumn(data.PassiveText, id, 5, "permanent");
                data.PassiveText = SetColumn(data.PassiveText, id, 6, "none");
            }
            AssertRejected(Run(data), "S01");
        }

        [Fact]
        public void Validate_RejectsTrueBodyLinkOnW22()
        {
            var data = Legal();
            data.PassiveText = SetColumn(data.PassiveText, "W22_P07", 5, "true_body_link");
            data.PassiveText = SetColumn(data.PassiveText, "W22_P07", 6, "true_body_active");
            AssertRejected(Run(data), "W22");
        }

        [Fact]
        public void Validate_RejectsUnknownWuhunForeignKey()
        {
            var data = Legal();
            data.ActiveText = SetColumn(data.ActiveText, "W01_A01", 1, "W09");
            AssertRejected(Run(data), "wuhun");
        }

        [Fact]
        public void Validate_RejectsVolumeAndPitchOutOfRange()
        {
            var loud = Legal();
            loud.PresentationText = SetColumn(loud.PresentationText, "W01_A01", 4, "1.5");
            AssertRejected(Run(loud), "volume");

            var silent = Legal();
            silent.PresentationText = SetColumn(silent.PresentationText, "W01_A01", 5, "0");
            AssertRejected(Run(silent), "pitch");
        }

        [Fact]
        public void Validate_RejectsEmptySoundKey()
        {
            var data = Legal();
            data.PresentationText = SetColumn(data.PresentationText, "W01_A01", 3, "");
            AssertRejected(Run(data), "sound_key");
        }

        [Fact]
        public void Validate_PartialModeAcceptsDeliberateSubset_WhileFullModeRejectsIt()
        {
            var subset = Subset();
            var full = Run(subset, FourCsvValidatorOptions.Full(SkillV2Fixture.WavKeys()));
            Assert.False(full.IsValid);

            var partial = Run(subset, FourCsvValidatorOptions.Partial(SkillV2Fixture.WavKeys()));
            Assert.True(partial.IsValid, partial.ToReport());
        }

        // ---------------- M4-02 切片 A2：wuhun.csv 外观两列（tint_rgb / form_kit）硬校验 ----------------

        [Fact]
        public void Validate_RejectsBadTintRgbFormat_WithLineNumberAndWuhunId()
        {
            var data = Legal();
            data.WuhunText = SetColumn(data.WuhunText, "B01", 7, "#FF8C4"); // 5 位 hex

            var report = Run(data);
            AssertRejected(report, "tint_rgb");
            AssertRejected(report, "B01");
            AssertRejected(report, "wuhun.csv:22"); // 表头第 1 行 + 20 只器武魂，B01 落在第 22 行
        }

        [Fact]
        public void Validate_RejectsUnknownFormKit_WithLineNumberAndWuhunId()
        {
            var data = Legal();
            data.WuhunText = SetColumn(data.WuhunText, "S01", 8, "boss_stag_typo");

            var report = Run(data);
            AssertRejected(report, "form_kit");
            AssertRejected(report, "S01");
            AssertRejected(report, "wuhun.csv:50"); // 表头 + 20 器 + 28 兽，S01 落在第 50 行
        }

        [Fact]
        public void Validate_RejectsMissingTintRgbOrFormKit_OnBeastAndBossRows()
        {
            var missingTint = Legal();
            missingTint.WuhunText = SetColumn(missingTint.WuhunText, "B05", 7, "");
            var tintReport = Run(missingTint);
            AssertRejected(tintReport, "tint_rgb");
            AssertRejected(tintReport, "B05");

            var missingKit = Legal();
            missingKit.WuhunText = SetColumn(missingKit.WuhunText, "B05", 8, "");
            var kitReport = Run(missingKit);
            AssertRejected(kitReport, "form_kit");
            AssertRejected(kitReport, "B05");
        }

        [Fact]
        public void Validate_RejectsWeaponRowWithBadTintRgbFormat()
        {
            // truebody-glow 波起器武魂可填 tint_rgb（武器光膜色），但必须是合法 #RRGGBB
            var badTint = Legal();
            badTint.WuhunText = SetColumn(badTint.WuhunText, "W01", 7, "#FF8C4"); // 5 位 hex
            var tintReport = Run(badTint);
            AssertRejected(tintReport, "tint_rgb");
            AssertRejected(tintReport, "W01");
            AssertRejected(tintReport, "wuhun.csv:2"); // W01 是第一行数据

            // 非十六进制字符同样拒
            var badChar = Legal();
            badChar.WuhunText = SetColumn(badChar.WuhunText, "W01", 7, "#GGGGGG");
            AssertRejected(Run(badChar), "tint_rgb");
        }

        [Fact]
        public void Validate_AcceptsWeaponRowWithLegalTintRgb()
        {
            // 器武魂填合法 6 位 hex 色值必须接受（留空也接受，回落默认暖沙色）
            var withTint = Legal();
            withTint.WuhunText = SetColumn(withTint.WuhunText, "W01", 7, "#7FD4FF");
            var report = Run(withTint);
            Assert.True(report.IsValid, report.ToReport());

            var bloom = Legal();
            bloom.WuhunText = SetColumn(bloom.WuhunText, "W01", 7, "");
            Assert.True(Run(bloom).IsValid);
        }

        [Fact]
        public void Validate_RejectsWeaponRowCarryingFormKit()
        {
            var kit = Legal();
            kit.WuhunText = SetColumn(kit.WuhunText, "W01", 8, "canine");
            var kitReport = Run(kit);
            AssertRejected(kitReport, "form_kit");
            AssertRejected(kitReport, "W01");
        }

        [Fact]
        public void Validate_AcceptsFull56RowGoldenDataset_All36BeastBossKitsWhitelisted()
        {
            // 完整 56 行金表全绿 + 36 只 beast/boss 的 form_kit 全部命中 FormKitCatalog 白名单
            var report = Run(Legal());
            Assert.True(report.IsValid, report.ToReport());
            Assert.Equal(56, report.WuhunCount);

            var beastBoss = new List<string>();
            foreach (string row in SkillV2Fixture.WuhunRows())
            {
                string[] c = row.Split('|');
                if (c[1] != "beast" && c[1] != "boss") continue;
                beastBoss.Add(c[0]);
                Assert.True(FormKitCatalog.IsKnownKit(c[8]), c[0] + " 的 form_kit '" + c[8] + "' 未收录进 FormKitCatalog");
            }
            Assert.Equal(36, beastBoss.Count);
        }

        [Fact]
        public void FormKitCatalog_KnownKitsCoversAll36_AndRejectsAliasesAndCaseVariants()
        {
            Assert.Equal(36, FormKitCatalog.KnownKits.Count);
            foreach (string kit in FormKitCatalog.KnownKits)
            {
                Assert.True(FormKitCatalog.IsKnownKit(kit));
                Assert.True(FormKitCatalog.IsKnownKit(" " + kit + " ")); // Trim 后仍命中
            }

            Assert.False(FormKitCatalog.IsKnownKit(null));
            Assert.False(FormKitCatalog.IsKnownKit(""));
            Assert.False(FormKitCatalog.IsKnownKit("   "));
            Assert.False(FormKitCatalog.IsKnownKit("canin"));          // 打错名
            Assert.False(FormKitCatalog.IsKnownKit("canine_extra"));   // 乱加后缀
            Assert.False(FormKitCatalog.IsKnownKit("CANINE"));         // 大小写不折叠，别名绕过拦截
            Assert.False(FormKitCatalog.IsKnownKit("Canine"));
        }

        // ---------------- M5-01 切片 1b：wuhun.csv 剖面五列（profile/tri_*/weakness_profile）硬校验 ----------------

        [Fact]
        public void Validate_RejectsUnknownProfile_WithLineNumberAndWuhunId()
        {
            var data = Legal();
            data.WuhunText = SetColumn(data.WuhunText, "B01", 9, "未收录定位");

            var report = Run(data);
            AssertRejected(report, "profile");
            AssertRejected(report, "B01");
            AssertRejected(report, "wuhun.csv:22"); // 表头第 1 行 + 20 只器武魂，B01 落在第 22 行
        }

        [Fact]
        public void Validate_RejectsBadTriValue_WithLineNumberAndWuhunId()
        {
            var data = Legal();
            data.WuhunText = SetColumn(data.WuhunText, "S01", 10, "极");

            var report = Run(data);
            AssertRejected(report, "tri_speed");
            AssertRejected(report, "S01");
            AssertRejected(report, "wuhun.csv:50"); // 表头 + 20 器 + 28 兽，S01 落在第 50 行
        }

        [Fact]
        public void Validate_RejectsUnknownWeaknessProfile_WithLineNumberAndWuhunId()
        {
            var data = Legal();
            data.WuhunText = SetColumn(data.WuhunText, "B05", 13, "未收录虚弱");

            var report = Run(data);
            AssertRejected(report, "weakness_profile");
            AssertRejected(report, "B05");
        }

        [Fact]
        public void Validate_RejectsMissingProfileColumns_OnBeastAndBossRows()
        {
            var missingProfile = Legal();
            missingProfile.WuhunText = SetColumn(missingProfile.WuhunText, "B05", 9, "");
            AssertRejected(Run(missingProfile), "profile");

            var missingTri = Legal();
            missingTri.WuhunText = SetColumn(missingTri.WuhunText, "B05", 11, "");
            AssertRejected(Run(missingTri), "tri_atkspd");

            var missingWeakness = Legal();
            missingWeakness.WuhunText = SetColumn(missingWeakness.WuhunText, "B05", 13, "");
            AssertRejected(Run(missingWeakness), "weakness_profile");
        }

        [Fact]
        public void Validate_RejectsWeaponRowsCarryingNonEmptyProfileColumns()
        {
            var profile = Legal();
            profile.WuhunText = SetColumn(profile.WuhunText, "W01", 9, "敏攻");
            var profileReport = Run(profile);
            AssertRejected(profileReport, "profile");
            AssertRejected(profileReport, "W01");

            var tri = Legal();
            tri.WuhunText = SetColumn(tri.WuhunText, "W01", 10, "高");
            AssertRejected(Run(tri), "tri_speed");

            var weakness = Legal();
            weakness.WuhunText = SetColumn(weakness.WuhunText, "W01", 13, "敏攻");
            AssertRejected(Run(weakness), "weakness_profile");
        }

        [Fact]
        public void Validate_AcceptsFull56RowGoldenDataset_All36BeastBossProfilesWhitelisted()
        {
            var report = Run(Legal());
            Assert.True(report.IsValid, report.ToReport());
            Assert.Equal(56, report.WuhunCount);

            var beastBoss = new List<string>();
            foreach (string row in SkillV2Fixture.WuhunRows())
            {
                string[] c = row.Split('|');
                if (c[1] != "beast" && c[1] != "boss") continue;
                beastBoss.Add(c[0]);
                Assert.True(BeastProfileRules.IsKnownProfile(c[9]), c[0] + " 的 profile '" + c[9] + "' 未收录");
                Assert.True(BeastProfileRules.IsKnownTri(c[10]), c[0] + " 的 tri_speed '" + c[10] + "' 非法");
                Assert.True(BeastProfileRules.IsKnownTri(c[11]), c[0] + " 的 tri_atkspd '" + c[11] + "' 非法");
                Assert.True(BeastProfileRules.IsKnownTri(c[12]), c[0] + " 的 tri_armor '" + c[12] + "' 非法");
                Assert.True(BeastProfileRules.IsKnownWeakness(c[13]), c[0] + " 的 weakness_profile '" + c[13] + "' 未收录");
            }
            Assert.Equal(36, beastBoss.Count);
        }

        // ---------------- IsValidPcm16Wav（GateTool check-data-v2 与 xUnit 共用的纯核心校验） ----------------

        [Fact]
        public void IsValidPcm16Wav_AcceptsStandardPcm16File()
        {
            string reason;
            Assert.True(FourCsvValidator.IsValidPcm16Wav(Pcm16Wav(8), out reason), reason);
            Assert.Null(reason);

            // 带 LIST 元数据 chunk（奇数长度需要 1 字节对齐）也要接受
            Assert.True(FourCsvValidator.IsValidPcm16Wav(Pcm16WavWithListChunk(8, 3), out reason), reason);
        }

        [Fact]
        public void IsValidPcm16Wav_RejectsNullAndTooShortBytes()
        {
            string reason;
            Assert.False(FourCsvValidator.IsValidPcm16Wav(null, out reason));
            Assert.False(string.IsNullOrEmpty(reason));

            Assert.False(FourCsvValidator.IsValidPcm16Wav(new byte[20], out reason));
            Assert.Contains("44", reason);
        }

        [Fact]
        public void IsValidPcm16Wav_RejectsMissingRiffOrWaveTag()
        {
            string reason;
            var notRiff = Pcm16Wav(8);
            notRiff[0] = (byte)'X';
            Assert.False(FourCsvValidator.IsValidPcm16Wav(notRiff, out reason));
            Assert.Contains("RIFF", reason);

            var notWave = Pcm16Wav(8);
            notWave[8] = (byte)'X';
            Assert.False(FourCsvValidator.IsValidPcm16Wav(notWave, out reason));
            Assert.Contains("WAVE", reason);
        }

        [Fact]
        public void IsValidPcm16Wav_RejectsNonPcmFormatAndNon16BitSamples()
        {
            string reason;
            var ieeeFloat = Pcm16Wav(8);
            WriteUInt16(ieeeFloat, 20, 3); // audio_format = IEEE float
            Assert.False(FourCsvValidator.IsValidPcm16Wav(ieeeFloat, out reason));
            Assert.Contains("audio_format", reason);

            var eightBit = Pcm16Wav(8);
            WriteUInt16(eightBit, 34, 8);
            Assert.False(FourCsvValidator.IsValidPcm16Wav(eightBit, out reason));
            Assert.Contains("bits_per_sample", reason);
        }

        [Fact]
        public void IsValidPcm16Wav_RejectsEmptyDataChunk()
        {
            string reason;
            Assert.False(FourCsvValidator.IsValidPcm16Wav(Pcm16Wav(0), out reason));
            Assert.Contains("data", reason);
        }

        [Fact]
        public void IsValidPcm16Wav_RejectsTruncatedOrOverrunningChunks()
        {
            string reason;

            var truncated = Pcm16Wav(8);
            Array.Resize(ref truncated, truncated.Length - 2);
            Assert.False(FourCsvValidator.IsValidPcm16Wav(truncated, out reason));
            Assert.Contains("截断", reason);

            var overrun = Pcm16Wav(8);
            WriteUInt32(overrun, 40, 40); // data chunk 声明 40 字节，但文件只剩 8 字节
            Assert.False(FourCsvValidator.IsValidPcm16Wav(overrun, out reason));
            Assert.Contains("超出", reason);
        }

        // ---------------- 辅助 ----------------

        private static FourCsvSourceData Legal()
        {
            return FourCsvSourceData.FromTexts(
                SkillV2Fixture.WuhunCsv(),
                SkillV2Fixture.ActiveCsv(),
                SkillV2Fixture.PassiveCsv(),
                SkillV2Fixture.PresentationCsv());
        }

        // 只保留 W01 与 W22 的局部数据集
        private static FourCsvSourceData Subset()
        {
            var keep = new HashSet<string>(StringComparer.Ordinal) { "W01", "W22" };
            return FourCsvSourceData.FromTexts(
                BuildSubset(SkillV2Fixture.WuhunHeader, SkillV2Fixture.WuhunRows(), keep),
                BuildSubset(SkillV2Fixture.ActiveHeader, SkillV2Fixture.ActiveRows(), keep),
                BuildSubset(SkillV2Fixture.PassiveHeader, SkillV2Fixture.PassiveRows(), keep),
                BuildSubset(SkillV2Fixture.PresentationHeader, SkillV2Fixture.PresentationRows(), keep));
        }

        private static string BuildSubset(string header, string[] rows, HashSet<string> wuhunIds)
        {
            var sb = new StringBuilder();
            sb.Append(header).Append('\n');
            for (int i = 0; i < rows.Length; i++)
            {
                string first = rows[i].Split('|')[0];
                string wid = first.StartsWith("W", StringComparison.Ordinal) || first.StartsWith("B", StringComparison.Ordinal) || first.StartsWith("S", StringComparison.Ordinal)
                    ? first.Substring(0, 3)
                    : "";
                if (!wuhunIds.Contains(wid)) continue;
                sb.Append(rows[i]).Append('\n');
            }
            return sb.ToString();
        }

        private static FourCsvValidationReport Run(FourCsvSourceData data, FourCsvValidatorOptions options = null)
        {
            return FourCsvValidator.Validate(data, options ?? FourCsvValidatorOptions.Full(SkillV2Fixture.WavKeys()));
        }

        private static void AssertRejected(FourCsvValidationReport report, string hint)
        {
            Assert.False(report.IsValid, "应当被拒绝，但通过了。提示检索：" + hint);
            foreach (string error in report.Errors)
            {
                if (error.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0) return;
            }
            Assert.Fail("未找到包含 '" + hint + "' 的错误。实际错误：\n" + report.ToReport());
        }

        private static byte[] Bytes(string text)
        {
            return new UTF8Encoding(false).GetBytes(text);
        }

        private static byte[] WithBom(string text)
        {
            byte[] body = Bytes(text);
            var raw = new byte[body.Length + 3];
            raw[0] = 0xEF; raw[1] = 0xBB; raw[2] = 0xBF;
            Array.Copy(body, 0, raw, 3, body.Length);
            return raw;
        }

        private static string SetColumn(string csv, string rowKey, int columnIndex, string newValue)
        {
            string[] lines = csv.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].StartsWith(rowKey + "|", StringComparison.Ordinal)) continue;
                string[] cols = lines[i].Split('|');
                cols[columnIndex] = newValue;
                lines[i] = string.Join("|", cols);
                return string.Join("\n", lines);
            }
            throw new InvalidOperationException("row not found: " + rowKey);
        }

        private static string DropRow(string csv, string rowKey)
        {
            string[] lines = csv.Split('\n');
            var kept = new List<string>();
            bool dropped = false;
            for (int i = 0; i < lines.Length; i++)
            {
                if (!dropped && lines[i].StartsWith(rowKey + "|", StringComparison.Ordinal))
                {
                    dropped = true;
                    continue;
                }
                kept.Add(lines[i]);
            }
            if (!dropped) throw new InvalidOperationException("row not found: " + rowKey);
            return string.Join("\n", kept);
        }

        private static string AddRow(string csv, string row)
        {
            return csv.TrimEnd('\n') + "\n" + row + "\n";
        }

        /// <summary>构造标准 44 字节头 + `dataBytes` 字节的 16-bit PCM WAV。</summary>
        private static byte[] Pcm16Wav(int dataBytes)
        {
            var bytes = new byte[44 + dataBytes];
            WriteAscii(bytes, 0, "RIFF");
            WriteUInt32(bytes, 4, (uint)(36 + dataBytes));
            WriteAscii(bytes, 8, "WAVE");
            WriteAscii(bytes, 12, "fmt ");
            WriteUInt32(bytes, 16, 16);      // fmt chunk 大小
            WriteUInt16(bytes, 20, 1);       // audio_format = PCM
            WriteUInt16(bytes, 22, 1);       // channels = mono
            WriteUInt32(bytes, 24, 44100);   // sample rate
            WriteUInt32(bytes, 28, 88200);   // byte rate
            WriteUInt16(bytes, 32, 2);       // block align
            WriteUInt16(bytes, 34, 16);      // bits_per_sample
            WriteAscii(bytes, 36, "data");
            WriteUInt32(bytes, 40, (uint)dataBytes);
            return bytes;
        }

        /// <summary>在 `fmt ` 与 `data` 之间插入一个任意长度（可为奇数）的 LIST chunk，验证 chunk 跳跃与对齐。</summary>
        private static byte[] Pcm16WavWithListChunk(int dataBytes, int listBytes)
        {
            int pad = (listBytes & 1) == 0 ? 0 : 1;
            int listTotal = 8 + listBytes + pad;
            var bytes = new byte[44 + listTotal + dataBytes];
            WriteAscii(bytes, 0, "RIFF");
            WriteUInt32(bytes, 4, (uint)(bytes.Length - 8));
            WriteAscii(bytes, 8, "WAVE");

            WriteAscii(bytes, 12, "fmt ");
            WriteUInt32(bytes, 16, 16);
            WriteUInt16(bytes, 20, 1);
            WriteUInt16(bytes, 22, 1);
            WriteUInt32(bytes, 24, 44100);
            WriteUInt32(bytes, 28, 88200);
            WriteUInt16(bytes, 32, 2);
            WriteUInt16(bytes, 34, 16);

            int listOffset = 36;
            WriteAscii(bytes, listOffset, "LIST");
            WriteUInt32(bytes, listOffset + 4, (uint)listBytes);

            int dataOffset = listOffset + listTotal;
            WriteAscii(bytes, dataOffset, "data");
            WriteUInt32(bytes, dataOffset + 4, (uint)dataBytes);
            return bytes;
        }

        private static void WriteAscii(byte[] bytes, int offset, string text)
        {
            for (int i = 0; i < text.Length; i++) bytes[offset + i] = (byte)text[i];
        }

        private static void WriteUInt16(byte[] bytes, int offset, ushort value)
        {
            bytes[offset] = (byte)(value & 0xFF);
            bytes[offset + 1] = (byte)((value >> 8) & 0xFF);
        }

        private static void WriteUInt32(byte[] bytes, int offset, uint value)
        {
            bytes[offset] = (byte)(value & 0xFF);
            bytes[offset + 1] = (byte)((value >> 8) & 0xFF);
            bytes[offset + 2] = (byte)((value >> 16) & 0xFF);
            bytes[offset + 3] = (byte)((value >> 24) & 0xFF);
        }
    }
}
