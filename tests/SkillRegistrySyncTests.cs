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
    /// M8-13a：服务器权威定义注册表 + 定义同步 RPC 的纯核心层契约。
    /// 覆盖：哈希聚合稳定性 / 分块往返 / 清单 diff / 同步状态机（限速、断点续传、超时收敛、版本协商）/
    ///       清单文本与注册表文档编解码 / 阶段1 迁移器 / 写入护栏 / 世界存档路径解析。
    /// 传输层（ZPackage/ZRoutedRpc 收发）离线不可测的部分走「源码锁」：锁注册点、调用点、尺寸常量消费链。
    /// </summary>
    public sealed class SkillRegistrySyncTests
    {
        private static readonly Encoding s_utf8 = new UTF8Encoding(false);

        // ============================================================================================
        // 定义构造助手
        // ============================================================================================

        private static SkillDefV3 Def(string id, string name = null)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = id, Name = name ?? id };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1";
            return def;
        }

        private static SkillRegistryManifest Manifest(params SkillDefV3[] defs)
        {
            return SkillRegistryManifestRules.Build(defs, 1);
        }

        // ============================================================================================
        // 1) 哈希聚合稳定性
        // ============================================================================================

        [Fact]
        public void Aggregate_ZerosOnEmptyButStable()
        {
            var empty = SkillRegistryManifestRules.Build(new List<SkillDefV3>(), 0);
            Assert.Equal(0, empty.Count);
            Assert.Equal(SkillRegistryHash.EmptyAggregateHash, empty.AggregateHash);
            // 空清单哈希是确定值（不是空串），否则「服务器空库」与「清单解析失败」无法区分
            Assert.Equal(64, empty.AggregateHash.Length);
            Assert.Equal(empty.AggregateHash, SkillRegistryHash.ComputeAggregate(null));
        }

        [Fact]
        public void Aggregate_IsOrderAndDuplicateInsensitive()
        {
            var a = new SkillRegistryEntry("CUST_A", "aa");
            var b = new SkillRegistryEntry("CUST_B", "bb");

            string hash1 = SkillRegistryHash.ComputeAggregate(new[] { a, b });
            string hash2 = SkillRegistryHash.ComputeAggregate(new[] { b, a });
            string hash3 = SkillRegistryHash.ComputeAggregate(new[] { b, a, a }); // 同 id 重复：后者胜，仍稳定

            Assert.Equal(hash1, hash2);
            Assert.Equal(hash1, hash3);
            Assert.Equal(64, hash1.Length);
            Assert.NotEqual(hash1, SkillRegistryHash.ComputeAggregate(new[] { a }));
        }

        [Fact]
        public void Aggregate_TracksSingleDefinitionDrift()
        {
            var m1 = Manifest(Def("CUST_A", "甲"), Def("CUST_B", "乙"));
            var m2 = Manifest(Def("CUST_A", "甲"), Def("CUST_B", "乙改"));
            Assert.NotEqual(m1.AggregateHash, m2.AggregateHash);
            Assert.Equal(m1.HashOf("CUST_A"), m2.HashOf("CUST_A"));
            Assert.NotEqual(m1.HashOf("CUST_B"), m2.HashOf("CUST_B"));
        }

        [Fact]
        public void Build_TruncatesAtMaxDefinitionsThroughNormalizeSingleSource()
        {
            // G-4：Build 曾经自写第二套去重（缺 200 截断）→ 客户端本地清单可能 >200 条而下载侧只认 200。
            // 现在统一走 NormalizeDefinitions：多出的条目必须被截断，且顺序/内容与单源规范化逐位一致。
            var defs = new List<SkillDefV3>();
            for (int i = 0; i < SkillRegistryLimits.MaxDefinitions + 5; i++) defs.Add(Def("CUST_" + i.ToString("D4")));

            var manifest = SkillRegistryManifestRules.Build(defs, 3);
            Assert.Equal(SkillRegistryLimits.MaxDefinitions, manifest.Count);
            Assert.Equal("CUST_0000", manifest.Entries[0].SkillId);
            Assert.Equal("CUST_0199", manifest.Entries[manifest.Count - 1].SkillId);

            int dropped;
            int truncated;
            var normalized = SkillRegistryMigration.NormalizeDefinitions(defs, SkillRegistryLimits.MaxDefinitions, out dropped, out truncated);
            Assert.Equal(SkillRegistryLimits.MaxDefinitions, normalized.Count);
            Assert.Equal(5, truncated);
            for (int i = 0; i < normalized.Count; i++)
            {
                Assert.Equal(normalized[i].SkillId, manifest.Entries[i].SkillId);
                Assert.Equal(SkillRegistryHash.ComputeDefinitionHash(normalized[i]), manifest.Entries[i].Hash);
            }
        }

        // ============================================================================================
        // 1b) 写库前组装（13b1 · G5 部分拉取修复）
        // ============================================================================================

        [Fact]
        public void Assembler_PartialPullCompletesFromLocalMatches()
        {
            // 真实高频路径（gate-13a-r3 G5）：客机首轮全量成功后本地 5 = 服务器 5，宿主新增 2 条 →
            // 客机只拉这 2 条。13a 只取实收 → 组装 2 ≠ 5 → 不写库也不写戳 → 新技能永不下发。
            var localA = Def("CUST_A", "甲");
            var localB = Def("CUST_B", "乙");
            var localC = Def("CUST_C", "丙");
            var newD = Def("CUST_D");
            var newE = Def("CUST_E");
            var server = Manifest(localA, localB, localC, newD, newE);

            var received = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal)
            {
                { "CUST_D", newD },
                { "CUST_E", newE },
            };
            var assembly = SkillRegistryAssembler.Assemble(server, received, new List<SkillDefV3> { localA, localB, localC });

            Assert.True(assembly.IsComplete);
            Assert.Empty(assembly.Missing);
            Assert.Empty(assembly.HashMismatch);
            Assert.Equal(server.Count, assembly.Definitions.Count);
            Assert.Equal(2, assembly.ReceivedFromWire);
            Assert.Equal(3, assembly.ReusedFromLocal);
            // 与清单同序（写库后下一轮零拉取的前提）
            var ids = new List<string>();
            for (int i = 0; i < assembly.Definitions.Count; i++) ids.Add(assembly.Definitions[i].SkillId);
            Assert.Equal(new[] { "CUST_A", "CUST_B", "CUST_C", "CUST_D", "CUST_E" }, ids.ToArray());
            Assert.Equal(server.AggregateHash, SkillRegistryHash.ComputeAggregate(
                new[]
                {
                    new SkillRegistryEntry("CUST_A", server.HashOf("CUST_A")),
                    new SkillRegistryEntry("CUST_B", server.HashOf("CUST_B")),
                    new SkillRegistryEntry("CUST_C", server.HashOf("CUST_C")),
                    new SkillRegistryEntry("CUST_D", server.HashOf("CUST_D")),
                    new SkillRegistryEntry("CUST_E", server.HashOf("CUST_E")),
                }));
        }

        [Fact]
        public void Assembler_RejectsStaleLocalHashAndReportsMissing()
        {
            // 本地同名但哈希不同（定义被宿主改过 / 本地手改过）→ 丢弃不拿旧定义冒充新清单
            var staleA = Def("CUST_A", "旧版");
            var serverA = Def("CUST_A", "新版");
            var serverB = Def("CUST_B");
            var server = Manifest(serverA, serverB);

            var assembly = SkillRegistryAssembler.Assemble(
                server,
                new Dictionary<string, SkillDefV3>(StringComparer.Ordinal),
                new List<SkillDefV3> { staleA });

            Assert.False(assembly.IsComplete);
            Assert.Equal(new[] { "CUST_A" }, assembly.HashMismatch);
            Assert.Equal(new[] { "CUST_B" }, assembly.Missing);
            Assert.Empty(assembly.Definitions);
        }

        [Fact]
        public void Assembler_HashMismatchAloneBlocksCompletion()
        {
            // 13b2（闸门 O1）：清单 2 条，A 本地哈希相符（可复用）、B 本地有旧版哈希不符（进 HashMismatch）
            // → Missing 为空但 Definitions 只有 1 条（半套）。IsComplete 必须为 false，
            // 否则会写半套定义进玩法并写戳（戳追上服务器版本后，坏死条目要等下次 def_version 变更才会重拉）。
            var goodA = Def("CUST_A");
            var staleB = Def("CUST_B", "旧版B");
            var server = Manifest(goodA, Def("CUST_B", "新版B"));

            var assembly = SkillRegistryAssembler.Assemble(
                server,
                new Dictionary<string, SkillDefV3>(StringComparer.Ordinal),
                new List<SkillDefV3> { goodA, staleB });

            Assert.Empty(assembly.Missing);
            Assert.Equal(new[] { "CUST_B" }, assembly.HashMismatch);
            Assert.Single(assembly.Definitions);
            Assert.False(assembly.IsComplete);
        }

        [Fact]
        public void Assembler_ForgedWirePayloadFallsBackToMatchingLocalCopy()
        {
            // 实收包解析出来但对不上清单哈希（对端版本不对/被篡改）：丢弃该副本，
            // 但本地恰好有对得上清单的副本 → 仍算完整（不白丢一次同步机会）
            var good = Def("CUST_A", "正版");
            var forged = Def("CUST_A", "被篡改");
            var server = Manifest(good);

            var assembly = SkillRegistryAssembler.Assemble(
                server,
                new Dictionary<string, SkillDefV3>(StringComparer.Ordinal) { { "CUST_A", forged } },
                new List<SkillDefV3> { good });

            Assert.True(assembly.IsComplete);
            Assert.Equal(0, assembly.ReceivedFromWire);
            Assert.Equal(1, assembly.ReusedFromLocal);
            Assert.Equal("正版", assembly.Definitions[0].Name);
        }

        [Fact]
        public void Assembler_EmptyManifestAndNullInputsAreSafe()
        {
            var empty = SkillRegistryAssembler.Assemble(SkillRegistryManifestRules.Build(null, 0), null, null);
            Assert.True(empty.IsComplete);
            Assert.Empty(empty.Definitions);

            var nullManifest = SkillRegistryAssembler.Assemble(null, null, null);
            Assert.True(nullManifest.IsComplete);
            Assert.Empty(nullManifest.Definitions);
        }

        [Fact]
        public void Build_DedupesByIdLastWinsAndSkipsInvalidIds()
        {
            var manifest = SkillRegistryManifestRules.Build(
                new[]
                {
                    Def("CUST_A", "旧"),
                    Def("CUST_A", "新"),
                    Def("", "空 id 不可同步"),
                    Def(new string('X', SkillRegistryLimits.MaxSkillIdLength + 1), "超长 id 不可同步"),
                    null
                },
                7);

            Assert.Equal(1, manifest.Count);
            Assert.Equal(7, manifest.DefVersion);
            Assert.Equal(SkillRegistryHash.ComputeDefinitionHash(Def("CUST_A", "新")), manifest.HashOf("CUST_A"));
        }

        // ============================================================================================
        // 2) 分块往返
        // ============================================================================================

        [Fact]
        public void Chunker_SplitsAtLimitAndJoinsBackExactly()
        {
            var payload = new byte[SkillRegistryLimits.MaxChunkBytes * 2 + 123];
            for (int i = 0; i < payload.Length; i++) payload[i] = (byte)(i * 31);

            var chunks = SkillRegistryChunker.Split(payload, SkillRegistryLimits.MaxChunkBytes);
            Assert.Equal(3, chunks.Count);
            Assert.Equal(SkillRegistryLimits.MaxChunkBytes, chunks[0].Length);
            Assert.Equal(SkillRegistryLimits.MaxChunkBytes, chunks[1].Length);
            Assert.Equal(123, chunks[2].Length);

            byte[] joined;
            Assert.True(SkillRegistryChunker.TryJoin(chunks, out joined));
            Assert.Equal(payload, joined);
        }

        [Fact]
        public void Chunker_EdgeCases_EmptyZeroAndTinyPayload()
        {
            Assert.Equal(0, SkillRegistryChunker.ChunkCount(0, SkillRegistryLimits.MaxChunkBytes));
            Assert.Empty(SkillRegistryChunker.Split(Array.Empty<byte>(), SkillRegistryLimits.MaxChunkBytes));

            var chunks = SkillRegistryChunker.Split(new byte[] { 1, 2, 3 }, SkillRegistryLimits.MaxChunkBytes);
            Assert.Single(chunks);
            byte[] joined;
            Assert.True(SkillRegistryChunker.TryJoin(chunks, out joined));
            Assert.Equal(new byte[] { 1, 2, 3 }, joined);
        }

        [Fact]
        public void Chunker_JoinRejectsEmptyOrHoleyChunkSets()
        {
            var payload = new byte[10];
            var chunks = SkillRegistryChunker.Split(payload, 4); // 4 + 4 + 2
            byte[] joined;

            Assert.False(SkillRegistryChunker.TryJoin(null, out joined));                                              // 无块集
            Assert.False(SkillRegistryChunker.TryJoin(Array.Empty<byte[]>(), out joined));                              // 空块集
            Assert.False(SkillRegistryChunker.TryJoin(new[] { chunks[0], null, chunks[2] }, out joined));               // 空洞
            Assert.False(SkillRegistryChunker.TryJoin(new[] { new byte[0], new byte[0] }, out joined));                 // 全零长

            // 拼接本身不替调用方数块（协议不携总字节数，比自算总长恒真的死校验已删）：缺一块照样拼成 8B。
            // 「收齐」的唯一判据是会话游标（Session_ChunkCountIsTheOnlyCompletenessBackstop），此处只钉纯函数口径。
            Assert.True(SkillRegistryChunker.TryJoin(new[] { chunks[0], chunks[1] }, out joined));
            Assert.Equal(8, joined.Length);
        }

        [Fact]
        public void Limits_MatchSpecProposal()
        {
            // 工单提案：单块 ≤30KB、单定义 ≤16KB、总数 ≤200；施工核实后落成常量，别处只许引用不许重写
            Assert.Equal(30 * 1024, SkillRegistryLimits.MaxChunkBytes);
            Assert.Equal(16 * 1024, SkillRegistryLimits.MaxDefinitionBytes);
            Assert.Equal(200, SkillRegistryLimits.MaxDefinitions);
        }

        // ============================================================================================
        // 3) 清单 diff
        // ============================================================================================

        [Fact]
        public void Diff_IdenticalManifestsNeedNothing()
        {
            var client = Manifest(Def("CUST_A"), Def("CUST_B"));
            var server = Manifest(Def("CUST_A"), Def("CUST_B"));

            var diff = SkillRegistryManifestRules.Diff(client, server);
            Assert.False(diff.RequiresPull);
            Assert.True(diff.IsIdentical);
        }

        [Fact]
        public void Diff_ReportsMissingChangedAndClientOnly()
        {
            var client = Manifest(Def("CUST_A", "甲"), Def("CUST_B", "乙"), Def("CUST_ONLY_LOCAL"));
            var server = Manifest(Def("CUST_A", "甲"), Def("CUST_B", "乙改"), Def("CUST_NEW"));

            var diff = SkillRegistryManifestRules.Diff(client, server);
            Assert.True(diff.RequiresPull);
            Assert.False(diff.IsIdentical);
            Assert.Equal(new[] { "CUST_B", "CUST_NEW" }, diff.NeedPull);          // 按服务器清单顺序（确定性）
            Assert.Equal(new[] { "CUST_ONLY_LOCAL" }, diff.ClientOnly);           // 客户端独有：报告但不拉取
        }

        [Fact]
        public void Diff_EmptyServerNeedsNothingButKeepsClientOnlyVisible()
        {
            var client = Manifest(Def("CUST_A"));
            var diff = SkillRegistryManifestRules.Diff(client, SkillRegistryManifestRules.Build(null, 0));
            Assert.False(diff.RequiresPull);
            Assert.Equal(new[] { "CUST_A" }, diff.ClientOnly);
        }

        // ============================================================================================
        // 4) 清单文本编解码（单包传输）+ 尺寸边界
        // ============================================================================================

        [Fact]
        public void ManifestText_RoundTrips()
        {
            var manifest = Manifest(Def("CUST_A"), Def("CUST_B"));
            string text = SkillRegistryManifestCodec.SerializeText(manifest);

            SkillRegistryManifest parsed;
            string error;
            Assert.True(SkillRegistryManifestCodec.TryParseText(text, out parsed, out error), error);
            Assert.Equal(manifest.DefVersion, parsed.DefVersion);
            Assert.Equal(manifest.AggregateHash, parsed.AggregateHash);
            Assert.Equal(manifest.Count, parsed.Count);
            Assert.Equal(manifest.HashOf("CUST_B"), parsed.HashOf("CUST_B"));
        }

        [Fact]
        public void ManifestText_EmptyRoundTripsSoCloudSaveClientsConverge()
        {
            // 回归锁（云端存档）：宿主在世界注册表不可用时发 SerializeText(null)，
            // 修前写出 `v1\t0\t\t0`（聚合空串）→ 客机按「首行聚合 == 条目复算」自洽校验必拒收，
            // 重试 3 次收敛 Failed（宿主库空 → 客机永远拿不到清单）。序列化侧必须回填空清单聚合哈希。
            string text = SkillRegistryManifestCodec.SerializeText(null);
            Assert.Equal("v1\t0\t" + SkillRegistryHash.EmptyAggregateHash + "\t0", text);

            SkillRegistryManifest parsed;
            string error;
            Assert.True(SkillRegistryManifestCodec.TryParseText(text, out parsed, out error), error);
            Assert.Equal(0, parsed.Count);
            Assert.Equal(0, parsed.DefVersion);
            Assert.Equal(SkillRegistryHash.EmptyAggregateHash, parsed.AggregateHash);

            // Build 得来的空清单（聚合已非空）往返逐位一致；两条空清单路径线上文本必须同形
            Assert.Equal(text, SkillRegistryManifestCodec.SerializeText(SkillRegistryManifestRules.Build(null, 0)));
        }

        [Fact]
        public void ManifestText_RejectsTamperedAggregateOrCount()
        {
            var manifest = Manifest(Def("CUST_A"));
            string text = SkillRegistryManifestCodec.SerializeText(manifest);

            SkillRegistryManifest parsed;
            string error;
            // 篡改首行声明的条目数
            string badCount = text.Replace("\t1\n", "\t2\n");
            Assert.False(SkillRegistryManifestCodec.TryParseText(badCount, out parsed, out error));
            Assert.Contains("条目数", error);

            // 篡改聚合哈希（条目复算不符 → 拒收，坏清单不冒充权威）
            string badHash = text.Replace(manifest.AggregateHash, new string('0', 64));
            Assert.False(SkillRegistryManifestCodec.TryParseText(badHash, out parsed, out error));
            Assert.Contains("聚合哈希", error);

            Assert.False(SkillRegistryManifestCodec.TryParseText(null, out parsed, out error));
            Assert.False(SkillRegistryManifestCodec.TryParseText("garbage", out parsed, out error));
        }

        [Fact]
        public void ManifestText_WorstCaseStillFitsSingleChunkBudget()
        {
            // 尺寸边界：200 条 × (80 长 id + 制表 + 64 位哈希 + 换行) ≈ 29.2KB，必须仍 ≤ 单块 30KB，
            // 否则「清单单包传输」的假设破了（这是 MaxSkillIdLength=80 与 MaxChunkBytes 的联动锁）。
            var defs = new List<SkillDefV3>(SkillRegistryLimits.MaxDefinitions);
            string prefix = "CUST_";
            for (int i = 0; i < SkillRegistryLimits.MaxDefinitions; i++)
            {
                string id = prefix + i.ToString("D3") + new string('x', SkillRegistryLimits.MaxSkillIdLength - prefix.Length - 3);
                defs.Add(Def(id));
            }
            var manifest = SkillRegistryManifestRules.Build(defs, 9);
            Assert.Equal(SkillRegistryLimits.MaxDefinitions, manifest.Count);

            int bytes = s_utf8.GetByteCount(SkillRegistryManifestCodec.SerializeText(manifest));
            Assert.True(bytes <= SkillRegistryLimits.MaxChunkBytes,
                "最坏清单 " + bytes + "B 超过单块预算 " + SkillRegistryLimits.MaxChunkBytes + "B");
        }

        // ============================================================================================
        // 5) 同步状态机
        // ============================================================================================

        private static SkillRegistrySyncSession Session(SkillRegistryManifest local, int clientDefVersion = 0)
        {
            return new SkillRegistrySyncSession(local, clientDefVersion);
        }

        [Fact]
        public void Session_RequestsManifestFirstThenStopsWhenHashesMatch()
        {
            var local = Manifest(Def("CUST_A"));
            var session = Session(local);

            SkillRegistryPullRequest request;
            Assert.Equal(SkillRegistryTickAction.RequestManifest, session.Tick(0f, out request));
            Assert.Null(request);
            Assert.Equal(SkillRegistrySyncStage.ManifestPending, session.Stage);

            session.OnManifestReply(Manifest(Def("CUST_A")), 0.3f);
            Assert.Equal(SkillRegistrySyncStage.Completed, session.Stage);
            Assert.Equal(0, session.PendingCount);
            Assert.Equal(SkillRegistryTickAction.Completed, session.Tick(0.3f, out request));
        }

        [Fact]
        public void Session_RateLimitsRequests()
        {
            var session = Session(Manifest(Def("CUST_A")));
            SkillRegistryPullRequest request;

            Assert.Equal(SkillRegistryTickAction.RequestManifest, session.Tick(0f, out request));
            // 在途未回：同一帧/下一帧都不重发
            Assert.Equal(SkillRegistryTickAction.None, session.Tick(0.01f, out request));
            session.OnManifestReply(Manifest(Def("CUST_A"), Def("CUST_B")), 0.02f);

            // 清单后限速 0.25s：立刻要下一块 → None；等到 0.25s 才放行
            Assert.Equal(SkillRegistryTickAction.None, session.Tick(0.1f, out request));
            Assert.Equal(SkillRegistryTickAction.RequestDefinition, session.Tick(0.28f, out request));
            Assert.Equal("CUST_B", request.SkillId);
            Assert.Equal(0, request.ChunkIndex);
        }

        [Fact]
        public void Session_PullsChangedDefinitionsAndCompletes()
        {
            var session = Session(Manifest(Def("CUST_A")));
            SkillRegistryPullRequest request;
            session.Tick(0f, out request);
            session.OnManifestReply(Manifest(Def("CUST_A"), Def("CUST_B")), 0.3f);

            float now = 0.6f;
            Assert.Equal(SkillRegistryTickAction.RequestDefinition, session.Tick(now, out request));
            byte[] payload = s_utf8.GetBytes(SkillDefV3Json.Serialize(Def("CUST_B")));
            byte[] done;
            Assert.True(session.OnChunkReply("CUST_B", 0, 1, payload, now, out done));
            Assert.Equal(payload, done);
            session.OnItemResult("CUST_B", true, now);

            Assert.Equal(SkillRegistrySyncStage.Completed, session.Stage);
            Assert.Equal(1, session.PulledCount);
            Assert.Equal(0, session.FailedCount);
        }

        [Fact]
        public void Session_ResumesFromNextChunkAfterTimeout()
        {
            var session = Session(Manifest());
            SkillRegistryPullRequest request;
            session.Tick(0f, out request);
            session.OnManifestReply(Manifest(Def("CUST_BIG")), 0.3f);

            // 第一块到手（1/3）
            Assert.Equal(SkillRegistryTickAction.RequestDefinition, session.Tick(0.6f, out request));
            byte[] chunk0 = new byte[10];
            byte[] done;
            Assert.False(session.OnChunkReply("CUST_BIG", 0, 3, chunk0, 0.6f, out done));

            // 第二块请求发出后不回包 → 超时重试仍从 chunkIndex=1 续传（不回退到 0）
            Assert.Equal(SkillRegistryTickAction.RequestDefinition, session.Tick(1.0f, out request));
            Assert.Equal(1, request.ChunkIndex);
            Assert.Equal(SkillRegistryTickAction.None, session.Tick(2.0f, out request));               // 在途：不重发
            // [规格同步 · mp-client-restrict-relax R6] 超时 5→10：按常量现算（不是放宽，仍钉超时边界行为）
            float timeoutAt = 1.0f + SkillRegistryLimits.RequestTimeoutSeconds + 0.5f;
            Assert.Equal(SkillRegistryTickAction.RequestDefinition, session.Tick(timeoutAt, out request));  // 超时 → 续传
            Assert.Equal(1, request.ChunkIndex);
            Assert.Equal(1, session.RetryCount);

            byte[] chunk1 = new byte[10];
            byte[] chunk2 = new byte[5];
            Assert.False(session.OnChunkReply("CUST_BIG", 1, 3, chunk1, timeoutAt + 0.1f, out done));
            Assert.True(session.OnChunkReply("CUST_BIG", 2, 3, chunk2, timeoutAt + 0.1f, out done));
            Assert.Equal(25, done.Length);
        }

        [Fact]
        public void Session_FailsAfterRetryBudgetExhausted()
        {
            var session = Session(Manifest());
            SkillRegistryPullRequest request;
            session.Tick(0f, out request);
            session.OnManifestReply(Manifest(Def("CUST_A")), 0.3f);

            // 边界精确（闸门 G-3a）：首发 1 次 + 重试 MaxRetriesPerItem 次（mp-client-restrict-relax R6：3→5）
            float now = 0.6f;
            Assert.Equal(SkillRegistryTickAction.RequestDefinition, session.Tick(now, out request)); // 第 1 次（首发）
            for (int retry = 1; retry <= SkillRegistryLimits.MaxRetriesPerItem; retry++)
            {
                now += SkillRegistryLimits.RequestTimeoutSeconds + 0.1f;
                Assert.Equal(SkillRegistryTickAction.RequestDefinition, session.Tick(now, out request)); // 超时 → 重发
                Assert.Equal(retry, session.RetryCount);
                Assert.Equal(SkillRegistrySyncStage.Pulling, session.Stage);   // 用满预算前不得收敛
                Assert.Equal("CUST_A", request.SkillId);                        // 重发的是同一条（不跳条）
            }

            // 预算用尽后的那次超时：RetryCount MaxRetriesPerItem+1 > MaxRetriesPerItem → 收敛 Failed，且不再发包
            now += SkillRegistryLimits.RequestTimeoutSeconds + 0.1f;
            Assert.Equal(SkillRegistryTickAction.Failed, session.Tick(now, out request));
            Assert.Null(request);
            Assert.Equal(SkillRegistrySyncStage.Failed, session.Stage);
            Assert.Equal(SkillRegistryLimits.MaxRetriesPerItem + 1, session.RetryCount);
            Assert.Contains("超时", session.LastErrorZh);
            // 失败后不再发请求（不无限重发）
            Assert.Equal(SkillRegistryTickAction.Failed, session.Tick(now + 999f, out request));
            Assert.Null(request);
        }

        [Fact]
        public void Session_SkipsBadDefinitionAndKeepsGoing()
        {
            var session = Session(Manifest());
            SkillRegistryPullRequest request;
            session.Tick(0f, out request);
            session.OnManifestReply(Manifest(Def("CUST_A"), Def("CUST_B")), 0.3f);

            Assert.Equal(SkillRegistryTickAction.RequestDefinition, session.Tick(0.6f, out request));
            Assert.Equal("CUST_A", request.SkillId);
            session.OnItemResult("CUST_A", false, 0.6f); // 哈希校验失败
            Assert.Equal(1, session.FailedCount);
            Assert.Equal(SkillRegistrySyncStage.Pulling, session.Stage);

            Assert.Equal(SkillRegistryTickAction.RequestDefinition, session.Tick(0.9f, out request));
            Assert.Equal("CUST_B", request.SkillId);
            session.OnItemResult("CUST_B", true, 0.9f);
            Assert.Equal(SkillRegistrySyncStage.Completed, session.Stage);
            Assert.Contains("跳过", session.LastErrorZh);
        }

        [Fact]
        public void Session_FlagsVersionRegressionButStillAdoptsServer()
        {
            var session = Session(Manifest(), clientDefVersion: 5);
            SkillRegistryPullRequest request;
            session.Tick(0f, out request);

            var server = SkillRegistryManifestRules.Build(new[] { Def("CUST_A") }, 4); // 服务器版本更低（世界回档）
            session.OnManifestReply(server, 0.3f);

            Assert.True(session.VersionRegression);
            Assert.Equal(4, session.ServerDefVersion);
            Assert.Equal(SkillRegistrySyncStage.Pulling, session.Stage); // 服务器权威：照常拉，不拒入
        }

        [Fact]
        public void Session_IgnoresOutOfOrderChunksAndForgedIds()
        {
            var session = Session(Manifest());
            SkillRegistryPullRequest request;
            session.Tick(0f, out request);
            session.OnManifestReply(Manifest(Def("CUST_A")), 0.3f);
            Assert.Equal(SkillRegistryTickAction.RequestDefinition, session.Tick(0.6f, out request));

            byte[] payload = new byte[8];
            byte[] done;
            Assert.False(session.OnChunkReply("CUST_A", 1, 2, payload, 0.6f, out done)); // 跳块 → 忽略
            Assert.False(session.OnChunkReply("CUST_OTHER", 0, 1, payload, 0.6f, out done)); // 非当前 id → 忽略
            Assert.False(session.OnChunkReply("CUST_A", 0, 1, null, 0.6f, out done));        // 空块 → 忽略
            Assert.True(session.OnChunkReply("CUST_A", 0, 1, payload, 0.6f, out done));      // 正常块
            Assert.Equal(payload, done);
        }

        [Fact]
        public void Session_ChunkCountIsTheOnlyCompletenessBackstop()
        {
            // 总长校验已删（协议不携总字节数，自算总长相比恒真）：收齐唯一判据是「已收块数 == chunkCount」，
            // 游标连续性由 Session_IgnoresOutOfOrderChunksAndForgedIds 锁住，这里钉住块数两条分支。
            var session = Session(Manifest());
            SkillRegistryPullRequest request;
            session.Tick(0f, out request);
            session.OnManifestReply(Manifest(Def("CUST_BIG")), 0.3f);
            Assert.Equal(SkillRegistryTickAction.RequestDefinition, session.Tick(0.6f, out request));

            byte[] done;
            Assert.False(session.OnChunkReply("CUST_BIG", 0, 3, new byte[] { 1, 2 }, 0.6f, out done));  // 1/3
            Assert.Null(done);
            Assert.False(session.OnChunkReply("CUST_BIG", 1, 2, new byte[] { 3 }, 0.6f, out done));     // 块数中途变化 → Failed
            Assert.Equal(SkillRegistrySyncStage.Failed, session.Stage);
            Assert.Contains("分块总数", session.LastErrorZh);
        }

        [Fact]
        public void Session_JoinsChunksInArrivalOrderAndEmitsOnce()
        {
            var session = Session(Manifest());
            SkillRegistryPullRequest request;
            session.Tick(0f, out request);
            session.OnManifestReply(Manifest(Def("CUST_BIG")), 0.3f);
            Assert.Equal(SkillRegistryTickAction.RequestDefinition, session.Tick(0.6f, out request));

            byte[] done;
            Assert.False(session.OnChunkReply("CUST_BIG", 0, 3, new byte[] { 1, 2 }, 0.6f, out done));
            Assert.Null(done);
            Assert.False(session.OnChunkReply("CUST_BIG", 1, 3, new byte[] { 3 }, 0.6f, out done));
            Assert.True(session.OnChunkReply("CUST_BIG", 2, 3, new byte[] { 4, 5 }, 0.6f, out done));
            Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, done);

            // 末块重复到达：游标已归零 → 不重复输出（在等 OnItemResult），不会拿半载入说事
            Assert.False(session.OnChunkReply("CUST_BIG", 2, 3, new byte[] { 4, 5 }, 0.6f, out done));
            Assert.Null(done);
        }

        [Fact]
        public void Session_EmptyServerManifestFromCloudSaveCompletesWithoutPull()
        {
            // 端到端锁（云端存档世界）：宿主库不可用 → 发空清单，客机必须零拉取完成（而非解析失败 → Failed）
            var session = Session(Manifest(Def("CUST_A")));
            SkillRegistryPullRequest request;
            Assert.Equal(SkillRegistryTickAction.RequestManifest, session.Tick(0f, out request));

            SkillRegistryManifest server;
            string error;
            Assert.True(SkillRegistryManifestCodec.TryParseText(
                SkillRegistryManifestCodec.SerializeText(null), out server, out error), error);

            session.OnManifestReply(server, 0.3f);
            Assert.Equal(SkillRegistrySyncStage.Completed, session.Stage);
            Assert.False(session.Diff.RequiresPull);
            Assert.Equal(0, session.PendingCount);
            Assert.Equal(0, session.FailedCount);
            Assert.Equal("", session.LastErrorZh);
            Assert.Equal(SkillRegistryTickAction.Completed, session.Tick(0.3f, out request));
        }

        [Fact]
        public void Session_TransportFailureCountsAsRetry()
        {
            var session = Session(Manifest(Def("CUST_A")));
            SkillRegistryPullRequest request;
            session.Tick(0f, out request);
            session.OnManifestReply(Manifest(Def("CUST_B")), 0.3f);
            session.Tick(0.6f, out request);

            session.OnTransportFailure(0.7f);
            Assert.Equal(1, session.RetryCount);
            Assert.Equal(SkillRegistrySyncStage.Pulling, session.Stage);

            // 边界精确（闸门 G-3a）：预算 MaxRetriesPerItem 次重试（mp-client-restrict-relax R6：3→5）
            // —— 前 N 次失败仍可继续，第 N+1 次才收敛（改为按常量计数，非手写 3 次）
            for (int i = 2; i <= SkillRegistryLimits.MaxRetriesPerItem; i++)
            {
                session.OnTransportFailure(0.7f + i * 0.1f);
                Assert.Equal(i, session.RetryCount);
                Assert.Equal(SkillRegistrySyncStage.Pulling, session.Stage);
            }

            session.OnTransportFailure(0.7f + (SkillRegistryLimits.MaxRetriesPerItem + 1) * 0.1f);
            Assert.Equal(SkillRegistryLimits.MaxRetriesPerItem + 1, session.RetryCount);
            Assert.Equal(SkillRegistrySyncStage.Failed, session.Stage);
        }

        [Fact]
        public void Session_ResetReturnsToIdle()
        {
            var session = Session(Manifest());
            SkillRegistryPullRequest request;
            session.Tick(0f, out request);
            session.OnManifestReply(Manifest(Def("CUST_A")), 0.3f);
            Assert.Equal(SkillRegistrySyncStage.Pulling, session.Stage);

            session.Reset();
            Assert.Equal(SkillRegistrySyncStage.Idle, session.Stage);
            Assert.Equal(0, session.PendingCount);
            Assert.Null(session.ServerManifest);
            Assert.Equal(SkillRegistryTickAction.RequestManifest, session.Tick(100f, out request));
        }

        // ============================================================================================
        // 6) 注册表文档编解码
        // ============================================================================================

        [Fact]
        public void Document_RoundTripsDefinitionsAndDefVersion()
        {
            var defs = new List<SkillDefV3> { Def("CUST_A"), Def("CUST_B", "乙") };
            string json = SkillRegistryDocumentCodec.Serialize(3, defs);

            int defVersion;
            List<SkillDefV3> parsed;
            string error;
            Assert.True(SkillRegistryDocumentCodec.TryParse(json, out defVersion, out parsed, out error), error);
            Assert.Equal(3, defVersion);
            Assert.Equal(2, parsed.Count);
            Assert.Equal("CUST_A", parsed[0].SkillId);
            Assert.Equal("乙", parsed[1].Name);
            // 逐定义哈希跨「写盘→读回」不变（同步链路的根本假设）
            Assert.Equal(SkillRegistryHash.ComputeDefinitionHash(defs[1]), SkillRegistryHash.ComputeDefinitionHash(parsed[1]));
        }

        [Fact]
        public void Document_ReadsStageOneLibraryWithoutDefVersion()
        {
            // 兼容阶段1 定义库文件（没有 def_version 键）：读得动，版本按 0 处理（首次同步照常协商）
            var defs = new List<SkillDefV3> { Def("CUST_A") };
            string stageOne = SkillForgeLibraryCodec.Serialize(defs);

            int defVersion;
            List<SkillDefV3> parsed;
            string error;
            Assert.True(SkillRegistryDocumentCodec.TryParse(stageOne, out defVersion, out parsed, out error), error);
            Assert.Equal(0, defVersion);
            Assert.Single(parsed);
        }

        [Fact]
        public void Document_RejectsBrokenJson()
        {
            int defVersion;
            List<SkillDefV3> parsed;
            string error;
            Assert.False(SkillRegistryDocumentCodec.TryParse("{\"def_version\":1,\"skills\":[", out defVersion, out parsed, out error));
            Assert.False(SkillRegistryDocumentCodec.TryParse(null, out defVersion, out parsed, out error));
        }

        // ============================================================================================
        // 7) 阶段1 迁移器（首次建册口径）
        // ============================================================================================

        [Fact]
        public void Migration_ImportsLocalLibrarySortedAndDeduped()
        {
            var result = SkillRegistryMigration.BootstrapFromLocal(new[]
            {
                Def("CUST_B"), Def("CUST_A"), Def("CUST_A", "新"), null, Def("")
            });
            Assert.Equal(2, result.Definitions.Count);
            Assert.Equal("CUST_A", result.Definitions[0].SkillId);
            Assert.Equal("新", result.Definitions[0].Name);   // 后者胜
            Assert.Equal("CUST_B", result.Definitions[1].SkillId);
            Assert.Equal(2, result.DroppedCount);             // null + 空 id
            Assert.Equal(0, result.TruncatedCount);
        }

        [Fact]
        public void Migration_TruncatesBeyondCapacityInStableOrder()
        {
            var local = new List<SkillDefV3>();
            for (int i = 0; i < 5; i++) local.Add(Def("CUST_" + i.ToString("D2")));

            var result = SkillRegistryMigration.BootstrapFromLocal(local, maxDefinitions: 3);
            Assert.Equal(3, result.Definitions.Count);
            Assert.Equal(2, result.TruncatedCount);
            Assert.Equal("CUST_00", result.Definitions[0].SkillId);
            Assert.Equal("CUST_02", result.Definitions[2].SkillId);
        }

        [Fact]
        public void Migration_NormalizeDefinitionsIsSingleSourceForDuplicates()
        {
            // 去重规则单源：迁移器/注册表加载/清单构建同口径（后者胜 + 有序 + 计数），
            // 否则手改注册表里的重复 id 会让清单哈希与下发定义不一致
            int dropped;
            int truncated;
            var defs = SkillRegistryMigration.NormalizeDefinitions(
                new[] { Def("CUST_A", "旧"), Def("CUST_A", "新"), Def("CUST_B") }, 200, out dropped, out truncated);
            Assert.Equal(2, defs.Count);
            Assert.Equal("新", defs[0].Name);
            Assert.Equal(0, dropped);   // 重复 id 算「合并」（后者胜），不算丢弃
            Assert.Equal(0, truncated);

            var manifest = SkillRegistryManifestRules.Build(defs, 1);
            Assert.Equal(SkillRegistryHash.ComputeDefinitionHash(Def("CUST_A", "新")), manifest.HashOf("CUST_A"));
        }

        [Fact]
        public void Migration_EmptyLibraryProducesEmptyRegistry()
        {
            var result = SkillRegistryMigration.BootstrapFromLocal(null);
            Assert.Empty(result.Definitions);
            Assert.Equal(SkillRegistryHash.EmptyAggregateHash,
                SkillRegistryManifestRules.Build(result.Definitions, 0).AggregateHash);
        }

        // ============================================================================================
        // 8) 写入护栏（14 单钳制插槽的默认实现）
        // ============================================================================================

        [Fact]
        public void WriteGate_AcceptsNormalDefinition()
        {
            Assert.Equal(SkillRegistryWriteStatus.Accepted, SkillRegistryWriteRules.DefaultGate(Def("CUST_A"), 0));
        }

        [Fact]
        public void WriteGate_RejectsEmptyLongOrNull()
        {
            Assert.Equal(SkillRegistryWriteStatus.RejectedInvalid, SkillRegistryWriteRules.DefaultGate(null, 0));
            Assert.Equal(SkillRegistryWriteStatus.RejectedEmptyId, SkillRegistryWriteRules.DefaultGate(Def(""), 0));
            Assert.Equal(SkillRegistryWriteStatus.RejectedIdTooLong,
                SkillRegistryWriteRules.DefaultGate(Def(new string('X', SkillRegistryLimits.MaxSkillIdLength + 1)), 0));
        }

        [Fact]
        public void WriteGate_RejectsTooManyDefinitions()
        {
            Assert.Equal(SkillRegistryWriteStatus.RejectedTooMany,
                SkillRegistryWriteRules.DefaultGate(Def("CUST_A"), SkillRegistryLimits.MaxDefinitions));
        }

        [Fact]
        public void WriteGate_RejectsOversizedDefinition()
        {
            var def = Def("CUST_BIG");
            def.DisplayDesc = new string('说', 6000); // 中文 3 字节/字 → 远超 16KB
            int bytes = SkillRegistryWriteRules.MeasureDefinitionBytes(def);
            Assert.True(bytes > SkillRegistryLimits.MaxDefinitionBytes);
            Assert.Equal(SkillRegistryWriteStatus.RejectedTooLarge, SkillRegistryWriteRules.DefaultGate(def, 0));
        }

        [Fact]
        public void TryUpsert_UpdatesInPlaceAndBumpsVersion()
        {
            var defs = new List<SkillDefV3> { Def("CUST_A", "旧") };
            int version = 1;

            int countBefore = defs.Count;
            var status = SkillRegistryWriteRules.TryUpsert(defs, Def("CUST_A", "新"), null, ref version);
            Assert.Equal(SkillRegistryWriteStatus.Accepted, status);
            Assert.Equal(countBefore, defs.Count);            // 覆盖不新增
            Assert.Equal("新", defs[0].Name);
            Assert.Equal(2, version);

            status = SkillRegistryWriteRules.TryUpsert(defs, Def("CUST_B"), null, ref version);
            Assert.Equal(SkillRegistryWriteStatus.Accepted, status);
            Assert.Equal(2, defs.Count);
            Assert.Equal(3, version);
        }

        [Fact]
        public void TryUpsert_RejectsWithoutMutating()
        {
            var defs = new List<SkillDefV3> { Def("CUST_A") };
            int version = 4;
            var status = SkillRegistryWriteRules.TryUpsert(defs, Def(""), null, ref version);
            Assert.Equal(SkillRegistryWriteStatus.RejectedEmptyId, status);
            Assert.Single(defs);
            Assert.Equal(4, version);   // 拒收不递增版本号
        }

        [Fact]
        public void TryUpsert_HonoursInjectedGateFromFourteen()
        {
            // 14 单插槽：注入更严的闸门时不进默认实现，且拒收不落库
            var defs = new List<SkillDefV3>();
            int version = 0;
            SkillRegistryWriteGate strictGate = (def, count) => SkillRegistryWriteStatus.RejectedInvalid;
            Assert.Equal(SkillRegistryWriteStatus.RejectedInvalid,
                SkillRegistryWriteRules.TryUpsert(defs, Def("CUST_A"), strictGate, ref version));
            Assert.Empty(defs);
            Assert.Equal(0, version);
        }

        // ============================================================================================
        // 9) 世界存档侧路径解析
        // ============================================================================================

        [Fact]
        public void Paths_AppendFolderAndFileToWorldSaveDirectory()
        {
            // 原版 World.GetSaveDirectory(FileSource, string) 实测形状：root + "/" + 世界名 + "/"（正斜杠结尾）
            string path = SkillRegistryPaths.ResolveRegistryPath("C:/Users/me/AppData/LocalLow/IronGate/Valheim/worlds_local/我的世界/");
            Assert.Equal("C:/Users/me/AppData/LocalLow/IronGate/Valheim/worlds_local/我的世界/DouluoDalu/custom_skills.json", path);
            Assert.Equal(path + ".bak", SkillRegistryPaths.ResolveRegistryBackupPath(path));            // 损坏备份
            Assert.Equal(path + ".presync.bak", SkillRegistryPaths.ResolvePresyncBackupPath(path));     // 同步前快照
            // 闸门 G-1：两种语义必须分名，否则同作用于本地定义库时互相覆盖
            Assert.Equal(".bak", SkillRegistryPaths.CorruptBackupSuffix);
            Assert.Equal(".presync.bak", SkillRegistryPaths.PresyncBackupSuffix);
            Assert.NotEqual(SkillRegistryPaths.ResolveRegistryBackupPath(path), SkillRegistryPaths.ResolvePresyncBackupPath(path));
            // 反斜杠结尾不叠第二个分隔符（保留调用方形状，交给 .NET 路径解析）
            Assert.Equal(@"D:\saves\w\DouluoDalu/custom_skills.json",
                SkillRegistryPaths.ResolveRegistryPath(@"D:\saves\w\"));
        }

        [Fact]
        public void Paths_RejectEmptyCloudAndRelativeRoots()
        {
            Assert.Null(SkillRegistryPaths.ResolveRegistryPath(null));
            Assert.Null(SkillRegistryPaths.ResolveRegistryPath(""));
            // 云存档世界 GetSaveDataPath 返回空串 → 原版拼出根相对路径；落盘会写到盘符根，纯函数无法与 Unix 绝对路径区分，
            // 真守卫是宿主层「存档根为空即放弃」（见 SourceLock_WorldPathGuardedByEmptySaveRoot）
            Assert.Null(SkillRegistryPaths.ResolveRegistryPath("C:worlds_local/我的世界/"));  // 盘符相对，不算绝对
            Assert.NotNull(SkillRegistryPaths.ResolveRegistryPath(@"D:\saves\w\"));            // 盘符绝对：允许
            Assert.NotNull(SkillRegistryPaths.ResolveRegistryPath("/home/me/saves/w/"));       // Unix 绝对：允许
            Assert.Null(SkillRegistryPaths.ResolveRegistryBackupPath(null));
            Assert.Null(SkillRegistryPaths.ResolvePresyncBackupPath(null));
            Assert.Null(SkillRegistryPaths.ResolvePresyncBackupPath(""));
        }

        // ============================================================================================
        // 10) 源码锁：RPC 注册点 / 调用点 / 尺寸常量消费链（RPC 收发本身离线不可测）
        // ============================================================================================

        [Fact]
        public void SourceLock_RegistryRpcsRegisteredAndWiredInCoopSyncManager()
        {
            string coop = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CoopSyncManager.cs"));

            // 两条新 RPC 必须经 CoopSyncManager 注册（与既有 14 条同一份名单，防「注册在别处各写一份」）
            Assert.Equal(1, CountOf(coop, "Register<ZPackage>(SkillRegistrySyncRuntime.RpcManifestName"));
            Assert.Equal(1, CountOf(coop, "Register<ZPackage>(SkillRegistrySyncRuntime.RpcDefinitionName"));
            // 回调壳必须存在（名字与注册同源常量）
            Assert.Contains("RPC_SkillRegistryManifest", coop);
            Assert.Contains("RPC_SkillRegistryDefinition", coop);

            // 调用点：建册（进世界一次）、客户端驱动（0.25s 拍子）、退出重置——三处缺一即为断环
            Assert.Equal(1, CountOf(coop, "SkillRegistrySyncRuntime.EnsureWorldRegistry()"));
            Assert.Equal(1, CountOf(coop, "SkillRegistrySyncRuntime.Tick(Time.time)"));
            Assert.Equal(1, CountOf(coop, "SkillRegistrySyncRuntime.ResetOnExitWorld()"));
        }

        [Fact]
        public void SourceLock_ChunkSizeConstantIsConsumedNotRedefined()
        {
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));
            // 分块必须走 Core 的分块器与常量（禁在宿主层手写 30*1024 之类的第二份口径）
            Assert.Contains("SkillRegistryChunker.Split(payload, SkillRegistryLimits.MaxChunkBytes)", runtime);
            Assert.Contains("SkillRegistryLimits.MaxDefinitionBytes", runtime);
            Assert.DoesNotContain("30 * 1024", runtime);
            Assert.DoesNotContain("16 * 1024", runtime);
            // gate-13a G-3b：只挡乘法拼写不够——硬编码十进制值同样能绕过，两种拼写都要锁
            Assert.DoesNotContain("30720", runtime);
            Assert.DoesNotContain("16384", runtime);
            // 值本身仍钉在 Core 常量上（两处口径同源）
            Assert.Contains("public const int MaxChunkBytes = 30 * 1024;",
                File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillRegistrySync.cs")));
        }

        [Fact]
        public void SourceLock_ManifestBuildReusesNormalizeDefinitions()
        {
            // G-4：清单构建不得再自写第二套去重（旧实现缺 200 截断）
            string core = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillRegistrySync.cs"));
            int build = core.IndexOf("public static SkillRegistryManifest Build(IEnumerable<SkillDefV3> defs, int defVersion)", StringComparison.Ordinal);
            Assert.True(build >= 0, "Build 签名变了：本锁需同步");
            int end = core.IndexOf("manifest.AggregateHash = SkillRegistryHash.ComputeAggregate(manifest.Entries);", build, StringComparison.Ordinal);
            Assert.True(end > build, "Build 方法体形状变了：本锁需同步");
            string body = core.Substring(build, end - build);
            Assert.Contains("SkillRegistryMigration.NormalizeDefinitions(", body);
            Assert.DoesNotContain("byId[", body);   // 本地第二套去重表不得回流
        }

        [Fact]
        public void SourceLock_ApplyClientCacheAssemblesWireAndLocalSingleSource()
        {
            // G5：写库前拼清单全集必须走 Core 单源组装（实收 ∪ 本地一致），禁再写一遍「只取实收」循环
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));
            Assert.Contains("SkillRegistryAssembler.Assemble(serverManifest, s_receivedDefs, SkillForgeLibraryStore.LoadAll())", runtime);
            Assert.DoesNotContain("s_receivedDefs.TryGetValue(e.SkillId, out def)", runtime);
            Assert.Contains("if (!assembly.IsComplete)", runtime);
            // 填只读缓存路径必须仍写同步戳（否则次次进世界重复协商；取最后一处 = 填缓存分支那个）
            int stamp = runtime.LastIndexOf("WriteClientStamp(s_session.ServerDefVersion, s_session.ServerAggregateHash)", StringComparison.Ordinal);
            int cacheFill = runtime.LastIndexOf("SkillRegistryClientCache.Build(ordered, s_session.ServerDefVersion, s_session.ServerAggregateHash)", StringComparison.Ordinal);
            Assert.True(cacheFill >= 0 && stamp > cacheFill, "填只读缓存之后必须写同步戳");
            // B7（D10）：客机同步不再覆盖写本地库文件（旧 AtomicWrite(cachePath) 不得回流）
            Assert.DoesNotContain("SkillForgeLibraryFile.AtomicWrite(cachePath", runtime);
        }

        [Fact]
        public void SourceLock_ApplyClientCacheNeverOverwritesOnEmptyOrFailed()
        {
            // gate-13a G-5：四条「不填缓存」守卫是防半套定义进玩法的承重逻辑，且宿主层离线跑不到——
            // 只能靠源码锁。删/挪任一守卫都必须红。B7（D10）：语义由「不覆盖本地库」变为「不填只读缓存」。
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));
            int apply = runtime.IndexOf("private static void ApplyClientCache()", StringComparison.Ordinal);
            Assert.True(apply >= 0, "ApplyClientCache 不见了：本锁需同步");
            int end = runtime.IndexOf("// RPC 收发", apply, StringComparison.Ordinal);
            Assert.True(end > apply, "ApplyClientCache 边界定位失败（RPC 收发注释缺失）");
            string body = runtime.Substring(apply, end - apply);

            Assert.Contains("serverManifest == null || serverManifest.Count == 0", body);          // ① 服务器空册
            Assert.Contains("if (string.IsNullOrEmpty(cachePath))", body);                          // ② 本地路径不可用
            Assert.Contains("if (s_session.FailedCount > 0)", body);                                // ③ 有失败条
            Assert.Contains("if (!assembly.IsComplete)", body);                                     // ④ 组装不齐
            // B7（D10）：不再覆盖写本地库、不再产生 .presync.bak；改为填只读内存缓存
            Assert.DoesNotContain("TryPresyncBackup(cachePath)", body);                              // 覆盖前快照已退场
            Assert.DoesNotContain("SkillForgeLibraryFile.AtomicWrite(cachePath", body);              // 不再写本地库文件
            Assert.DoesNotContain("SkillForgeLibraryStore.Reload()", body);                          // 不再重载本地库
            Assert.Contains("s_clientCache = SkillRegistryClientCache.Empty;", body);                 // 守卫拦下/失败 = 空缓存
            Assert.Contains("s_clientCache = SkillRegistryClientCache.Build(ordered, s_session.ServerDefVersion, s_session.ServerAggregateHash)", body);
            // 守卫顺序：空册 → 零拉取 → 路径 → 失败条 → 组装不齐（与注释口径一致，不许乱序）
            int empty = body.IndexOf("serverManifest.Count == 0", StringComparison.Ordinal);
            int zeroPull = body.IndexOf("if (diff == null || !diff.RequiresPull)", StringComparison.Ordinal);
            int noPath = body.IndexOf("if (string.IsNullOrEmpty(cachePath))", StringComparison.Ordinal);
            int failed = body.IndexOf("if (s_session.FailedCount > 0)", StringComparison.Ordinal);
            int assembled = body.IndexOf("if (!assembly.IsComplete)", StringComparison.Ordinal);
            Assert.True(empty >= 0 && zeroPull > empty && noPath > zeroPull && failed > noPath && assembled > failed,
                "ApplyClientCache 守卫顺序变了（空册→零拉取→路径→失败条→组装不齐）");
        }

        [Fact]
        public void SourceLock_CacheWriteReloadsLibraryAndConsumers()
        {
            // B7（D10 / spec §7.2）：客机只读缓存填好后必须刷新消费面（抽签池/执行计划/显示条目），
            // 否则新定义拖到重启才生效；本地库文件不参与（不再写盘、不再本地库 Reload）。
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));
            int cacheFill = runtime.IndexOf("s_clientCache = SkillRegistryClientCache.Build(ordered, s_session.ServerDefVersion, s_session.ServerAggregateHash);", StringComparison.Ordinal);
            int consumers = runtime.IndexOf("SkillSystem.ReloadCustomDefinitions();", StringComparison.Ordinal);
            Assert.True(cacheFill > 0, "ApplyClientCache 必须填 SkillRegistryClientCache（Build 单源）");
            Assert.True(consumers > cacheFill, "填缓存后必须紧跟消费面刷新（抽签池/执行计划/显示条目）");
            Assert.DoesNotContain("int reloaded = SkillForgeLibraryStore.Reload();", runtime);       // 旧本地库写盘后重载已退场

            string store = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillForgeLibraryStore.cs"));
            Assert.Contains("public static int Reload()", store);
            Assert.Contains("s_loaded = false;", store);                     // 真丢缓存（不是空转）
            Assert.Contains("s_defs.Clear();", store);

            string skills = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            Assert.Contains("public static void ReloadCustomDefinitions()", skills);
        }

        [Fact]
        public void SourceLock_WorldPathGuardedByEmptySaveRoot()
        {
            // 云存档世界（GetSaveDataPath 返回空串）会拼出根相对路径 "/worlds_local/<世界>/"；
            // 纯函数区分不了它和 Unix 绝对路径，所以宿主层必须先判空再算路，否则会往盘符根写文件。
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));
            Assert.Contains("Utils.GetSaveDataPath(FileHelpers.FileSource.Local)", runtime);
            Assert.Contains("if (string.IsNullOrEmpty(saveRoot)) return null;", runtime);
            Assert.Contains("World.GetSaveDirectory(FileHelpers.FileSource.Local, worldName)", runtime);
            Assert.Contains("SkillRegistryPaths.ResolveRegistryPath(dir)", runtime);
        }

        [Fact]
        public void SourceLock_UnknownRpcKindsIgnoredInsteadOfThrowing()
        {
            // 换包边界：旧端不认识新 RPC 由 ZRpc.HandlePackage 静默丢弃（IL 实证：字典未命中直接 ret）；
            // 新端收到未知 kind 也必须忽略而非抛错，否则 13b/14 扩字段当天就会把对端炸掉。
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));
            Assert.Contains("未知 kind", runtime);
            Assert.Contains("KindManifestReply", runtime);
            Assert.Contains("KindDefinitionReply", runtime);
            Assert.Contains("KindDefinitionMissing", runtime);
        }

        [Fact]
        public void SourceLock_PresyncBackupKeptApartFromCorruptRescue()
        {
            // 闸门 G-1：本地定义库这一个文件上压着两种备份语义——
            // ① SkillForgeLibraryFile.TryLoad 的损坏抢救（path + ".bak"）② 同步前快照（应为 .presync.bak）。
            // 共名则后写者覆盖前者（抢救备份顶掉旧库快照），所以宿主层两条路必须各走各的解析入口。
            // B7（D10 / spec §7.4）：客机不再覆盖写本地库 ⇒ .presync.bak 语义退场：宿主调用与定义删除，
            // Core 常量保留（旧文件仍在玩家磁盘，文档要能解释）且注释追加取代注。
            string libFile = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillForgeLibraryFile.cs"));
            Assert.Contains("File.Copy(path, path + \".bak\", true)", libFile);   // 抢救备份名字未动

            string core = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillRegistrySync.cs"));
            Assert.Contains("public const string PresyncBackupSuffix = \".presync.bak\";", core);   // 常量保留
            Assert.Contains("ResolvePresyncBackupPath", core);
            Assert.Contains("1.1.0 起客机不再覆盖写本地库", core);                                // 取代注

            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));
            Assert.DoesNotContain("TryPresyncBackup(", runtime);                                    // 调用与定义均已退场
            Assert.Contains("TryCorruptBackup(state.Path)", runtime);                               // 注册表解析失败 → 抢救名
            Assert.Contains("ResolveRegistryBackupPath(path)", runtime);
            Assert.DoesNotContain("ResolveRegistryBackupPath(cachePath)", runtime);                 // 快照不得再用抢救备份名
            Assert.DoesNotContain("path + \".bak\"", runtime);                                       // 宿主层不得手写第二份后缀
        }

        [Fact]
        public void SourceLock_ZeroPullSteadyStateWritesStampWithoutWarning()
        {
            // 稳态误报回归锁：本地库与服务器一致时 Diff.RequiresPull == false → Completed → ApplyClientCache，
            // 但本轮一条定义都没拉（s_receivedDefs 空）。若没有零拉取分支，会掉进「只收到 N 条」缺条分支：
            // 打 LogWarning + 跳过写戳（def_version 永不更新，次次进世界重复协商）。钉住分支先后与内容。
            // B7（D10）：客机定义来源只有只读缓存 ⇒ 零拉取不得提前 return，仍要落入下方同一组装入口
            // （实收空 + 本地库按清单哈希复核 ⇒ 全集复用本地）填缓存；不得在零拉取分支里打 LogWarning。
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));
            int zeroPull = runtime.IndexOf("if (diff == null || !diff.RequiresPull)", StringComparison.Ordinal);
            Assert.True(zeroPull >= 0, "ApplyClientCache 缺零拉取分支（Diff.RequiresPull == false）");
            int nextGate = runtime.IndexOf("if (string.IsNullOrEmpty(cachePath))", zeroPull);
            Assert.True(nextGate > zeroPull, "零拉取分支后应紧跟既有的缓存路径守卫");
            int shortfall = runtime.IndexOf("条但只组装出", StringComparison.Ordinal);
            Assert.True(shortfall > zeroPull, "零拉取分支必须先于「组装不齐」告警分支");

            string branch = runtime.Substring(zeroPull, nextGate - zeroPull);
            Assert.DoesNotContain("LogWarning", branch);
            Assert.DoesNotContain("return;", branch);   // 零拉取不得跳过只读缓存填充（B7）
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        /// <summary>不重叠计数（源码锁用：同一字面量出现次数）。</summary>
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
