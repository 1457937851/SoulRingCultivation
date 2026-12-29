using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 工单 02 切片 C2：非技能变身音效白名单（<see cref="MorphAudioCatalog"/>）五重门禁 ——
    /// 非空 / 无重复 / 全小写 `.wav` 命名 / 与 `data/skill_presentation.csv` 所用音效零冲突 /
    /// 每个文件真实在盘且符合 16-bit PCM 44.1kHz 单声道规范。
    /// </summary>
    public sealed class MorphAudioCatalogTests
    {
        private const string PresentationFile = "skill_presentation.csv";
        private const int WavSampleRate = 44100;
        private const int WavChannels = 1;
        private const int WavBitsPerSample = 16;

        [Fact]
        public void MorphSoundFiles_NonEmptyUniqueAndAllLowercaseWavNames()
        {
            string[] files = MorphAudioCatalog.MorphSoundFiles;
            Assert.NotNull(files);
            Assert.True(files.Length > 0, "MorphAudioCatalog.MorphSoundFiles 为空");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < files.Length; i++)
            {
                string name = files[i];
                Assert.False(string.IsNullOrWhiteSpace(name), "第 " + i + " 个变身音效名为空");
                Assert.True(seen.Add(name), "变身音效清单出现重复项：" + name);
                Assert.Equal(name, name.ToLowerInvariant());                       // 全小写规范
                Assert.EndsWith(".wav", name, StringComparison.Ordinal);          // 显式 .wav 后缀
                Assert.DoesNotContain("/", name);
                Assert.DoesNotContain("\\", name);
            }
        }

        [Fact]
        public void MorphSoundFiles_NeverCollideWithPresentationCsvSoundKeys()
        {
            // 与表现表所用音效零交集：MorphAudioCatalog 只登记「代码直播、不经技能音效表」的变身音效，
            // 一旦重叠说明双口径漂移（同一 wav 被两套机制引用）。
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePresentationCsv(
                ReadDataFile(PresentationFile), PresentationFile, errors);
            Assert.Empty(errors);

            var csvSounds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                csvSounds.Add(SkillCsvV2Parser.NormalizeSoundKey(row.SoundKey));
            }

            foreach (string name in MorphAudioCatalog.MorphSoundFiles)
            {
                Assert.False(csvSounds.Contains(name),
                    "变身音效 " + name + " 同时被 skill_presentation.csv 引用，白名单与表现表双口径冲突");
            }
        }

        [Fact]
        public void MorphSoundFiles_EachExistsOnDiskAndIsPcm16Mono44k()
        {
            string soundsDir = SoundsDir();
            Assert.True(Directory.Exists(soundsDir), "找不到音效目录：" + soundsDir);

            foreach (string name in MorphAudioCatalog.MorphSoundFiles)
            {
                string path = Path.Combine(soundsDir, name);
                Assert.True(File.Exists(path), "MorphAudioCatalog 声明的变身音效不在盘上：" + name);
                byte[] bytes = File.ReadAllBytes(path);

                string reason;
                Assert.True(FourCsvValidator.IsValidPcm16Wav(bytes, out reason),
                    name + " 不是可播放的 16-bit PCM WAV：" + reason);

                int fmtOffset, fmtSize, dataOffset, dataSize;
                Assert.True(FindChunk(bytes, "fmt ", out fmtOffset, out fmtSize), name + " 缺少 fmt chunk");
                Assert.True(FindChunk(bytes, "data", out dataOffset, out dataSize), name + " 缺少 data chunk");

                Assert.Equal(1, ReadU16(bytes, fmtOffset));                        // audio_format = 整数 PCM
                Assert.Equal(WavChannels, ReadU16(bytes, fmtOffset + 2));           // 单声道
                Assert.Equal(WavSampleRate, (int)ReadU32(bytes, fmtOffset + 4));     // 44100 Hz
                Assert.Equal(WavBitsPerSample, ReadU16(bytes, fmtOffset + 14));     // 16-bit
            }
        }

        [Fact]
        public void IsMorphSoundFile_MatchesCatalogCaseInsensitively()
        {
            foreach (string name in MorphAudioCatalog.MorphSoundFiles)
            {
                Assert.True(MorphAudioCatalog.IsMorphSoundFile(name));
                Assert.True(MorphAudioCatalog.IsMorphSoundFile(name.ToUpperInvariant()));
            }
            Assert.False(MorphAudioCatalog.IsMorphSoundFile(""));
            Assert.False(MorphAudioCatalog.IsMorphSoundFile(null));
            Assert.False(MorphAudioCatalog.IsMorphSoundFile("cast_fire.wav")); // 表现表音效，不在白名单
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string SoundsDir()
        {
            return Path.Combine(RepoRoot(), "data", "Sounds");
        }

        private static string ReadDataFile(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return new System.Text.UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static bool FindChunk(byte[] bytes, string tag, out int payloadOffset, out int size)
        {
            payloadOffset = -1;
            size = -1;
            int offset = 12;
            while (offset + 8 <= bytes.Length)
            {
                string id = new string(new[] { (char)bytes[offset], (char)bytes[offset + 1], (char)bytes[offset + 2], (char)bytes[offset + 3] });
                long chunkSize = ReadU32(bytes, offset + 4);
                if (id == tag)
                {
                    payloadOffset = offset + 8;
                    size = (int)chunkSize;
                    return payloadOffset + size <= bytes.Length;
                }
                offset = offset + 8 + (int)chunkSize + ((chunkSize & 1L) != 0L ? 1 : 0);
            }
            return false;
        }

        private static int ReadU16(byte[] bytes, int offset)
        {
            return bytes[offset] | (bytes[offset + 1] << 8);
        }

        private static long ReadU32(byte[] bytes, int offset)
        {
            return (uint)(bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24));
        }
    }
}
