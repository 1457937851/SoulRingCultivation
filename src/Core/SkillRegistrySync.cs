using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-13a 服务器权威定义注册表 + 定义同步 RPC —— 纯核心层（零 Unity / BepInEx / Harmony / Valheim 引用）。
    // 四块职责，全部纯函数、离线 xUnit 可直接断言：
    //   1) 哈希清单：逐定义哈希（复用 SkillDefV3Hash，与 12 单同源）+ 清单聚合哈希 + 清单 diff；
    //   2) 分块：清单/定义的文本载荷分块与拼接（单块 ≤30KB、单定义 ≤16KB，上限来源见 13a 取证记录）；
    //   3) 同步状态机：哈希清单先行 → 拉取式分块载荷，带限速、断点续传、版本协商与重试收敛；
    //   4) 世界存档侧注册表文档 + 阶段1 迁移器 + 写入护栏（钳制本体归 14 单，本层只留接口）。
    // 传输层（ZPackage / ZRoutedRpc / 原版存档 API）在 src/SkillRegistrySyncRuntime.cs，本层不认识任何原版符号。
    // ============================================================================================

    /// <summary>
    /// 定义同步的尺寸与节奏上限（13a 施工核实结论，见 CHANGELOG/完工报告「尺寸上限取证」）：
    /// Valheim 自身对 ZPackage 无硬上限（<c>ZRpc.SendPackage</c> 直传、<c>ZSteamSocket.Recv</c> 按消息实际长度分配），
    /// 硬上限来自底层传输（Steam 单消息 512KB，超限 <c>SendMessageToConnection</c> 返回非 OK 只记日志且不出队）。
    /// 故本 Mod 自设 30KB/块（约 17 倍余量）与 16KB/定义，避免单包过大导致重传代价与跨端 MTU 分片放大。
    /// </summary>
    public static class SkillRegistryLimits
    {
        /// <summary>单个 RPC 载荷块上限（字节）。提案值 30KB，施工取整 30720。</summary>
        public const int MaxChunkBytes = 30 * 1024;

        /// <summary>单个定义规范化 JSON 上限（字节）。与 14 单钳制默认值同源。</summary>
        public const int MaxDefinitionBytes = 16 * 1024;

        /// <summary>服务器定义总数上限。与 14 单钳制默认值同源。</summary>
        public const int MaxDefinitions = 200;

        /// <summary>
        /// skill_id 上限（超过视为非法定义）：清单整包是单包传输（不再分块），最坏尺寸 =
        /// 200 条 × (80 长 id + 制表 + 64 位十六进制哈希 + 换行) ≈ 29.2KB < 30KB 单块预算；
        /// 放宽到 96 会顶破预算（32.4KB），所以这是与 <see cref="MaxChunkBytes"/> 联动的硬边界。
        /// </summary>
        public const int MaxSkillIdLength = 80;

        /// <summary>两次请求之间的最小间隔（秒）：4 req/s，200 条定义最坏 ~50s 拉完。</summary>
        public const float MinRequestIntervalSeconds = 0.25f;

        /// <summary>单次请求在途超时（秒）：超时视为丢包，计入重试（mp-client-restrict-relax R6：5→10）。</summary>
        public const float RequestTimeoutSeconds = 10f;

        /// <summary>单条目重试上限：超限即失败收敛（不无限重发打爆对端；mp-client-restrict-relax R6：3→5）。</summary>
        public const int MaxRetriesPerItem = 5;
    }

    /// <summary>清单条目：一个 skill_id 对应的规范化定义哈希（小写十六进制 SHA256）。</summary>
    public sealed class SkillRegistryEntry
    {
        public SkillRegistryEntry(string skillId, string hash)
        {
            SkillId = skillId ?? "";
            Hash = hash ?? "";
        }

        public string SkillId { get; }

        public string Hash { get; }
    }

    /// <summary>
    /// 定义清单（哈希清单）：<see cref="DefVersion"/> 用于版本协商，<see cref="Entries"/> 按 skill_id 升序，
    /// <see cref="AggregateHash"/> 是聚合哈希（清单先行比对的唯一短证据）。
    /// </summary>
    public sealed class SkillRegistryManifest
    {
        private readonly List<SkillRegistryEntry> _entries = new List<SkillRegistryEntry>();

        public int DefVersion { get; set; }

        public string AggregateHash { get; set; } = "";

        public IReadOnlyList<SkillRegistryEntry> Entries { get { return _entries; } }

        public int Count { get { return _entries.Count; } }

        public void Add(SkillRegistryEntry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.SkillId)) return;
            _entries.Add(entry);
        }

        /// <summary>按 skill_id 精确查哈希（未命中返回 null）。</summary>
        public string HashOf(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return null;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].SkillId, skillId, StringComparison.Ordinal)) return _entries[i].Hash;
            }
            return null;
        }
    }

    /// <summary>哈希口径单一真源：逐定义哈希复用 12 单的 <see cref="SkillDefV3Hash"/>，聚合哈希在本类收口。</summary>
    public static class SkillRegistryHash
    {
        /// <summary>逐定义哈希 = SHA256(规范化 JSON UTF-8)，与 12 单 <c>SkillCustomGrantRegistry</c> 同源。</summary>
        public static string ComputeDefinitionHash(SkillDefV3 def)
        {
            return def == null ? "" : SkillDefV3Hash.ComputeSha256(def);
        }

        /// <summary>载荷哈希 = 规范化 JSON 字节的 SHA256（客户端收齐分块后校验用，与逐定义哈希逐位一致）。</summary>
        public static string ComputePayloadHash(byte[] canonicalJsonUtf8)
        {
            if (canonicalJsonUtf8 == null) return "";
            return Hex(Sha256(canonicalJsonUtf8));
        }

        /// <summary>
        /// 清单聚合哈希 = SHA256("id\nhash\n" 逐条拼接)，条目**先按 skill_id Ordinal 升序、同 id 后者胜**，
        /// 因此与输入顺序、重复条目无关（书写顺序/枚举顺序变化不改变聚合哈希）。
        /// </summary>
        public static string ComputeAggregate(IEnumerable<SkillRegistryEntry> entries)
        {
            var byId = new Dictionary<string, string>(StringComparer.Ordinal);
            var order = new List<string>();
            if (entries != null)
            {
                foreach (var e in entries)
                {
                    if (e == null || string.IsNullOrEmpty(e.SkillId)) continue;
                    if (!byId.ContainsKey(e.SkillId)) order.Add(e.SkillId);
                    byId[e.SkillId] = e.Hash ?? "";
                }
            }
            order.Sort(StringComparer.Ordinal);

            var sb = new StringBuilder(order.Count * 80 + 32);
            for (int i = 0; i < order.Count; i++)
            {
                sb.Append(order[i]).Append('\n').Append(byId[order[i]]).Append('\n');
            }
            return Hex(Sha256(new UTF8Encoding(false).GetBytes(sb.ToString())));
        }

        /// <summary>空清单的聚合哈希（服务器库为空时的稳定值，客户端据此零拉取）。</summary>
        public static readonly string EmptyAggregateHash = ComputeAggregate(null);

        private static byte[] Sha256(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return sha.ComputeHash(bytes);
            }
        }

        private static string Hex(byte[] digest)
        {
            var sb = new StringBuilder(digest.Length * 2);
            for (int i = 0; i < digest.Length; i++)
            {
                sb.Append(digest[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }

    /// <summary>清单差异：<see cref="NeedPull"/> 客户端缺失或哈希不符（按服务器清单顺序，确定性），
    /// <see cref="ClientOnly"/> 客户端独有（服务器权威但本片不主动删本地，仅记日志）。</summary>
    public sealed class SkillRegistryDiff
    {
        public readonly List<string> NeedPull = new List<string>();
        public readonly List<string> ClientOnly = new List<string>();

        public bool RequiresPull { get { return NeedPull.Count > 0; } }

        public bool IsIdentical { get { return NeedPull.Count == 0 && ClientOnly.Count == 0; } }
    }

    /// <summary>清单构建与 diff（纯函数）。</summary>
    public static class SkillRegistryManifestRules
    {
        /// <summary>
        /// 由定义集合建清单，规范化**复用 <see cref="SkillRegistryMigration.NormalizeDefinitions"/> 单一入口**：
        /// 跳空元素、跳过空/超长 skill_id、同 id 后者覆盖（与 <c>SkillForgeLibraryStore.Save</c> 的 upsert 同口径）、
        /// 按 id 升序、超 <see cref="SkillRegistryLimits.MaxDefinitions"/> 截断，最后逐条算哈希 + 聚合哈希。
        /// 为什么必须复用而不是本地再写一套：13a 曾在此自写第二套去重（**缺 200 截断**），踩中 M8 三大断环根因之
        /// 「同语义两处各写」——客户端本地清单输入是定义库本体（编辑器无 200 上限），一旦 &gt;200 条，
        /// 就会出现「清单 N 条 vs 下载侧只认 200 条」的每次进服全量白拉。
        /// </summary>
        public static SkillRegistryManifest Build(IEnumerable<SkillDefV3> defs, int defVersion)
        {
            int dropped;
            int truncated;
            var normalized = SkillRegistryMigration.NormalizeDefinitions(
                AsReadOnlyList(defs), SkillRegistryLimits.MaxDefinitions, out dropped, out truncated);

            var manifest = new SkillRegistryManifest { DefVersion = defVersion };
            for (int i = 0; i < normalized.Count; i++)
            {
                var def = normalized[i];
                if (def == null) continue;
                manifest.Add(new SkillRegistryEntry(def.SkillId ?? "", SkillRegistryHash.ComputeDefinitionHash(def)));
            }
            manifest.AggregateHash = SkillRegistryHash.ComputeAggregate(manifest.Entries);
            return manifest;
        }

        /// <summary>把任意 <see cref="IEnumerable{T}"/> 定义集合交给单源规范化入口（已是只读列表则不复制）。</summary>
        private static IReadOnlyList<SkillDefV3> AsReadOnlyList(IEnumerable<SkillDefV3> defs)
        {
            if (defs == null) return null;
            var list = defs as IReadOnlyList<SkillDefV3>;
            if (list != null) return list;
            var copy = new List<SkillDefV3>();
            foreach (var def in defs) copy.Add(def);
            return copy;
        }

        /// <summary>清单 diff：服务器为权威集合，按服务器顺序挑出「缺/哈希不符」的 skill_id。</summary>
        public static SkillRegistryDiff Diff(SkillRegistryManifest client, SkillRegistryManifest server)
        {
            var diff = new SkillRegistryDiff();
            if (server == null) return diff;

            var clientHash = new Dictionary<string, string>(StringComparer.Ordinal);
            if (client != null)
            {
                for (int i = 0; i < client.Entries.Count; i++)
                {
                    var e = client.Entries[i];
                    if (e != null && !string.IsNullOrEmpty(e.SkillId)) clientHash[e.SkillId] = e.Hash;
                }
            }

            var serverIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < server.Entries.Count; i++)
            {
                var e = server.Entries[i];
                if (e == null || string.IsNullOrEmpty(e.SkillId)) continue;
                serverIds.Add(e.SkillId);
                string mine;
                if (!clientHash.TryGetValue(e.SkillId, out mine) || !string.Equals(mine, e.Hash, StringComparison.OrdinalIgnoreCase))
                {
                    diff.NeedPull.Add(e.SkillId);
                }
            }
            if (client != null)
            {
                for (int i = 0; i < client.Entries.Count; i++)
                {
                    var e = client.Entries[i];
                    if (e == null || string.IsNullOrEmpty(e.SkillId)) continue;
                    if (!serverIds.Contains(e.SkillId)) diff.ClientOnly.Add(e.SkillId);
                }
            }
            return diff;
        }
    }

    /// <summary>
    /// 客户端写库前的「服务器全集组装」**单一入口**（13b1 修部分拉取：宿主加条后客机永不下发）。
    ///
    /// 背景：13a 的 <c>ApplyClientCache</c> 只用「本世界实收」拼清单全集——首轮全量成功后本地 5 / 服务器 5，
    /// 宿主新增 2 条 → 客机只拉这 2 条 → 拼出 2 ≠ 7 → 不写库也不写戳，于是**宿主后续新增的自定义魂技永远下不来**，
    /// 且每次进世界重复协商 + 一条告警。
    ///
    /// 规则（按服务器清单顺序逐条取定义，两种来源合一）：
    ///   ① 本世界实收（<paramref name="received"/>，收包处已过哈希 + 解析校验）；
    ///   ② 否则取本地库里 **id 与哈希都与清单一致** 的条目（增量同步只拉差异条，其余已在本机）；
    ///   ③ 有候选但哈希都对不上 → 记进 <see cref="Result.HashMismatch"/> 并丢弃（不拿旧定义冒充新清单）；
    ///   ④ 两处都没有 → 记进 <see cref="Result.Missing"/>。
    /// 只有 <see cref="Result.IsComplete"/> 为真才允许写库（防半套定义进玩法）。
    /// 为何要收口到一处：「只收本条」与「实收∪本地一致」是同一语义的两种写法，分散在调用方就会再次分叉。
    /// </summary>
    public static class SkillRegistryAssembler
    {
        public sealed class Result
        {
            public Result(List<SkillDefV3> definitions, List<string> missing, List<string> hashMismatch, int receivedFromWire, int reusedFromLocal)
            {
                Definitions = definitions ?? new List<SkillDefV3>();
                Missing = missing ?? new List<string>();
                HashMismatch = hashMismatch ?? new List<string>();
                ReceivedFromWire = receivedFromWire;
                ReusedFromLocal = reusedFromLocal;
            }

            /// <summary>与服务器清单同序的完整定义集合（仅在 <see cref="IsComplete"/> 为真时代表服务器全集）。</summary>
            public List<SkillDefV3> Definitions { get; }

            /// <summary>清单有、两个来源都没有的 skill_id（说明还缺拉取）。</summary>
            public List<string> Missing { get; }

            /// <summary>有候选定义但哈希与清单不符（已丢弃，不参与写库）。</summary>
            public List<string> HashMismatch { get; }

            /// <summary>来自本轮拉取（实收）的条数。</summary>
            public int ReceivedFromWire { get; }

            /// <summary>复用本地库（id + 哈希与清单一致）的条数。</summary>
            public int ReusedFromLocal { get; }

            /// <summary>
            /// 只有「一条不缺」且「没有哈希不符的候选」才算完整（13b2 收口 13b1 闸门 O1）。
            /// 为何要把 <see cref="HashMismatch"/> 也算进来：它表示「清单里这条有候选、但候选的哈希对不上清单」——
            /// 那条定义**没有**进 <see cref="Definitions"/>，此时 <see cref="Missing"/> 为空但集合是半套
            /// （清单 5 条只组装出 4 条）。只看 Missing 会误判 IsComplete=true → 写半套定义进玩法 + 写戳，
            /// 之后因为戳已追上服务器版本，本轮坏死条目要等下一次 def_version 变更才会重拉。
            /// </summary>
            public bool IsComplete { get { return Missing.Count == 0 && HashMismatch.Count == 0; } }
        }

        public static Result Assemble(
            SkillRegistryManifest serverManifest,
            IReadOnlyDictionary<string, SkillDefV3> received,
            IReadOnlyList<SkillDefV3> localDefs)
        {
            var definitions = new List<SkillDefV3>();
            var missing = new List<string>();
            var hashMismatch = new List<string>();
            int fromWire = 0;
            int reused = 0;

            var localById = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);
            if (localDefs != null)
            {
                for (int i = 0; i < localDefs.Count; i++)
                {
                    var local = localDefs[i];
                    if (local == null || string.IsNullOrEmpty(local.SkillId)) continue;
                    localById[local.SkillId] = local;   // 同 id 后者胜（与定义库 upsert 同口径）
                }
            }

            if (serverManifest == null) return new Result(definitions, missing, hashMismatch, fromWire, reused);

            for (int i = 0; i < serverManifest.Entries.Count; i++)
            {
                var entry = serverManifest.Entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.SkillId)) continue;

                bool hasCandidate = false;
                bool used = false;

                SkillDefV3 wired;
                if (received != null && received.TryGetValue(entry.SkillId, out wired) && wired != null)
                {
                    hasCandidate = true;
                    if (string.Equals(SkillRegistryHash.ComputeDefinitionHash(wired), entry.Hash, StringComparison.OrdinalIgnoreCase))
                    {
                        definitions.Add(wired);
                        fromWire++;
                        used = true;
                    }
                }

                if (!used)
                {
                    SkillDefV3 local;
                    if (localById.TryGetValue(entry.SkillId, out local) && local != null)
                    {
                        hasCandidate = true;
                        if (string.Equals(SkillRegistryHash.ComputeDefinitionHash(local), entry.Hash, StringComparison.OrdinalIgnoreCase))
                        {
                            definitions.Add(local);
                            reused++;
                            used = true;
                        }
                    }
                }

                if (!used)
                {
                    if (hasCandidate) hashMismatch.Add(entry.SkillId);
                    else missing.Add(entry.SkillId);
                }
            }

            return new Result(definitions, missing, hashMismatch, fromWire, reused);
        }
    }

    /// <summary>
    /// 清单线上文本编解码（单包传输，不另开分块流）：
    /// 首行 <c>v1\t&lt;def_version&gt;\t&lt;aggregate&gt;\t&lt;count&gt;</c>，其后每行 <c>&lt;id&gt;\t&lt;hash&gt;</c>。
    /// id 里的制表/换行/反斜杠转义（hash 是定长十六进制，原样）。
    /// </summary>
    public static class SkillRegistryManifestCodec
    {
        public const string LineHeader = "v1";

        /// <summary>
        /// 序列化清单。聚合哈希为空（空清单 / 手工构造未填）时按条目现算回填：
        /// 解析侧唯一自洽判据是「首行聚合哈希 == 条目复算值」，这里若写空串，空清单会被自己的校验永久拒收
        /// （云端存档世界宿主发送 <c>SerializeText(null)</c> 即 <c>v1\t0\t\t0</c>，客机解析失败重试 3 次收敛 Failed）。
        /// </summary>
        public static string SerializeText(SkillRegistryManifest manifest)
        {
            var m = manifest ?? new SkillRegistryManifest();
            string aggregate = m.AggregateHash;
            if (string.IsNullOrEmpty(aggregate)) aggregate = SkillRegistryHash.ComputeAggregate(m.Entries);
            var sb = new StringBuilder(m.Count * 80 + 64);
            sb.Append(LineHeader).Append('\t')
              .Append(m.DefVersion.ToString(CultureInfo.InvariantCulture)).Append('\t')
              .Append(aggregate).Append('\t')
              .Append(m.Count.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < m.Entries.Count; i++)
            {
                var e = m.Entries[i];
                if (e == null || string.IsNullOrEmpty(e.SkillId)) continue;
                sb.Append('\n').Append(Esc(e.SkillId)).Append('\t').Append(e.Hash ?? "");
            }
            return sb.ToString();
        }

        public static bool TryParseText(string text, out SkillRegistryManifest manifest, out string error)
        {
            manifest = null;
            error = null;
            if (text == null)
            {
                error = "清单文本为空";
                return false;
            }

            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            if (lines.Length == 0) { error = "清单文本无首行"; return false; }

            string[] head = lines[0].Split('\t');
            if (head.Length != 4 || head[0] != LineHeader)
            {
                error = "清单首行格式不合法：" + lines[0];
                return false;
            }
            int defVersion;
            if (!int.TryParse(head[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out defVersion) || defVersion < 0)
            {
                error = "清单 def_version 不合法：" + head[1];
                return false;
            }
            int count;
            if (!int.TryParse(head[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out count) || count < 0)
            {
                error = "清单条目数不合法：" + head[3];
                return false;
            }

            var m = new SkillRegistryManifest { DefVersion = defVersion, AggregateHash = head[2] ?? "" };
            int parsed = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0) continue;
                int tab = line.IndexOf('\t');
                if (tab <= 0)
                {
                    error = "清单条目行不合法：" + line;
                    return false;
                }
                string id = Unesc(line.Substring(0, tab));
                string hash = line.Substring(tab + 1);
                if (string.IsNullOrEmpty(id) || hash.Length == 0)
                {
                    error = "清单条目行缺字段：" + line;
                    return false;
                }
                m.Add(new SkillRegistryEntry(id, hash));
                parsed++;
            }
            if (parsed != count)
            {
                error = "清单条目数与首行声明不一致（声明 " + count.ToString(CultureInfo.InvariantCulture)
                        + " / 实收 " + parsed.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }

            // 聚合哈希以条目为准复核：对端伪造/截断首行数字都能在这里被抓住（空聚合=空清单也自洽）
            string recomputed = SkillRegistryHash.ComputeAggregate(m.Entries);
            if (!string.Equals(recomputed, m.AggregateHash, StringComparison.OrdinalIgnoreCase))
            {
                error = "清单聚合哈希与条目不符（首行 " + m.AggregateHash + " / 复算 " + recomputed + "）";
                return false;
            }

            manifest = m;
            return true;
        }

        private static string Esc(string s)
        {
            if (s.IndexOf('\\') < 0 && s.IndexOf('\t') < 0 && s.IndexOf('\n') < 0 && s.IndexOf('\r') < 0) return s;
            var sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\') sb.Append("\\\\");
                else if (c == '\t') sb.Append("\\t");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private static string Unesc(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
                char n = s[++i];
                if (n == '\\') sb.Append('\\');
                else if (n == 't') sb.Append('\t');
                else if (n == 'n') sb.Append('\n');
                else if (n == 'r') sb.Append('\r');
                else sb.Append(n);
            }
            return sb.ToString();
        }
    }

    /// <summary>分块与拼接：定义载荷按 ≤<see cref="SkillRegistryLimits.MaxChunkBytes"/> 切片，收齐后按到达顺序拼接。
    /// 完整性不靠总长：协议不携总字节数，分块连续性与块数由 <see cref="SkillRegistrySyncSession.OnChunkReply"/> 的游标兜底。</summary>
    public static class SkillRegistryChunker
    {
        public static int ChunkCount(int totalBytes, int chunkBytes)
        {
            if (totalBytes <= 0) return 0;
            if (chunkBytes <= 0) chunkBytes = SkillRegistryLimits.MaxChunkBytes;
            return (totalBytes + chunkBytes - 1) / chunkBytes;
        }

        public static List<byte[]> Split(byte[] payload, int chunkBytes)
        {
            if (payload == null) throw new ArgumentNullException("payload");
            if (chunkBytes <= 0) chunkBytes = SkillRegistryLimits.MaxChunkBytes;
            var chunks = new List<byte[]>(ChunkCount(payload.Length, chunkBytes));
            int at = 0;
            while (at < payload.Length)
            {
                int len = Math.Min(chunkBytes, payload.Length - at);
                var chunk = new byte[len];
                Buffer.BlockCopy(payload, at, chunk, 0, len);
                chunks.Add(chunk);
                at += len;
            }
            return chunks;
        }

        /// <summary>
        /// 按到达顺序拼接分块（空集/空洞一律 false，绝不返回半截定义）。**不校验总长**：协议不携总字节数，
        /// 调用方若把自算总长传回来比，就只能与自身恒等（曾经的死校验）。真正的兜底在调用方——
        /// <see cref="SkillRegistrySyncSession.OnChunkReply"/> 只接受 chunkIndex == 当前游标的块，
        /// 收齐判据为「已收块数 == chunkCount」，故到达这里的块集必然连续无缺；
        /// 载荷真伪由逐条哈希（清单声明 vs 实收）+ 逐定义 JSON 解析校验。
        /// </summary>
        public static bool TryJoin(IReadOnlyList<byte[]> chunks, out byte[] joined)
        {
            joined = null;
            if (chunks == null || chunks.Count == 0) return false;
            int total = 0;
            for (int i = 0; i < chunks.Count; i++)
            {
                if (chunks[i] == null) return false;
                total += chunks[i].Length;
            }
            if (total <= 0) return false;   // 全零长块集：没有任何载荷可拼

            var buffer = new byte[total];
            int at = 0;
            for (int i = 0; i < chunks.Count; i++)
            {
                Buffer.BlockCopy(chunks[i], 0, buffer, at, chunks[i].Length);
                at += chunks[i].Length;
            }
            joined = buffer;
            return true;
        }
    }

    public enum SkillRegistrySyncStage
    {
        Idle,
        ManifestPending,
        Pulling,
        Completed,
        Failed
    }

    public enum SkillRegistryTickAction
    {
        None,
        RequestManifest,
        RequestDefinition,
        Completed,
        Failed
    }

    /// <summary>一次定义拉取请求（skill_id + 第几块）；断点续传即「同一 id 的下一个 chunkIndex」。</summary>
    public sealed class SkillRegistryPullRequest
    {
        public SkillRegistryPullRequest(string skillId, int chunkIndex)
        {
            SkillId = skillId ?? "";
            ChunkIndex = chunkIndex;
        }

        public string SkillId { get; }

        public int ChunkIndex { get; }
    }

    /// <summary>
    /// 客户端同步状态机（纯函数，零 Unity 依赖）：
    /// Idle → RequestManifest（限速）→ ManifestPending → 收到清单 → Pulling（逐条逐块，断点续传）→ Completed / Failed。
    /// 所有时间参数由调用方注入（不用 Time.time），故离线 xUnit 可逐秒驱动断言。
    /// 失败收敛：单请求在途超时 → 重试计数；超过 <see cref="SkillRegistryLimits.MaxRetriesPerItem"/> → Failed（不无限重发）。
    /// </summary>
    public sealed class SkillRegistrySyncSession
    {
        private readonly List<string> _pending = new List<string>();
        private readonly List<byte[]> _chunks = new List<byte[]>();
        private readonly float _minInterval;
        private readonly int _maxRetries;
        private readonly float _timeout;

        private float _lastActivityAt = float.NegativeInfinity;
        private bool _inFlight;
        private int _chunkIndex;
        private int _chunkCount;

        public SkillRegistrySyncSession(
            SkillRegistryManifest localManifest,
            int clientDefVersion = 0,
            float minRequestIntervalSeconds = SkillRegistryLimits.MinRequestIntervalSeconds,
            int maxRetriesPerItem = SkillRegistryLimits.MaxRetriesPerItem,
            float requestTimeoutSeconds = SkillRegistryLimits.RequestTimeoutSeconds)
        {
            LocalManifest = localManifest;
            ClientDefVersion = clientDefVersion < 0 ? 0 : clientDefVersion;
            _minInterval = minRequestIntervalSeconds < 0f ? 0f : minRequestIntervalSeconds;
            _maxRetries = maxRetriesPerItem < 0 ? 0 : maxRetriesPerItem;
            _timeout = requestTimeoutSeconds <= 0f ? SkillRegistryLimits.RequestTimeoutSeconds : requestTimeoutSeconds;
        }

        public SkillRegistryManifest LocalManifest { get; private set; }

        /// <summary>客户端上次成功同步到的注册表版本号（无缓存 = 0），随清单请求上行做版本协商。</summary>
        public int ClientDefVersion { get; private set; }

        public string LocalAggregateHash { get { return LocalManifest != null ? (LocalManifest.AggregateHash ?? "") : ""; } }

        public SkillRegistrySyncStage Stage { get; private set; } = SkillRegistrySyncStage.Idle;

        public SkillRegistryManifest ServerManifest { get; private set; }

        public SkillRegistryDiff Diff { get; private set; }

        public int ServerDefVersion { get; private set; }

        public string ServerAggregateHash { get; private set; } = "";

        /// <summary>服务器版本号低于客户端已知版本：照常采用（服务器权威），仅记日志提示「注册表被回退」。</summary>
        public bool VersionRegression { get; private set; }

        public int PulledCount { get; private set; }

        public int FailedCount { get; private set; }

        public int RetryCount { get; private set; }

        public string LastErrorZh { get; private set; } = "";

        public int PendingCount { get { return _pending.Count; } }

        public string CurrentSkillId { get { return _pending.Count > 0 ? _pending[0] : null; } }

        public int CurrentChunkIndex { get { return _chunkIndex; } }

        /// <summary>驱动下一次动作（限速 + 在途超时 + 断点续传都在这里收口）。</summary>
        public SkillRegistryTickAction Tick(float now, out SkillRegistryPullRequest request)
        {
            request = null;
            if (Stage == SkillRegistrySyncStage.Failed) return SkillRegistryTickAction.Failed;
            if (Stage == SkillRegistrySyncStage.Completed) return SkillRegistryTickAction.Completed;

            if (_inFlight && now - _lastActivityAt > _timeout)
            {
                _inFlight = false;
                RetryCount++;
                if (RetryCount > _maxRetries)
                {
                    Fail("同步请求超时（已重试 " + _maxRetries.ToString(CultureInfo.InvariantCulture) + " 次）");
                    return SkillRegistryTickAction.Failed;
                }
                LastErrorZh = "同步请求超时，准备重试";
            }

            if (_inFlight) return SkillRegistryTickAction.None;
            if (Stage != SkillRegistrySyncStage.Idle && now - _lastActivityAt < _minInterval) return SkillRegistryTickAction.None;

            if (Stage == SkillRegistrySyncStage.Idle)
            {
                Stage = SkillRegistrySyncStage.ManifestPending;
            }

            if (Stage == SkillRegistrySyncStage.ManifestPending)
            {
                _inFlight = true;
                _lastActivityAt = now;
                return SkillRegistryTickAction.RequestManifest;
            }

            if (_pending.Count == 0)
            {
                Stage = SkillRegistrySyncStage.Completed;
                return SkillRegistryTickAction.Completed;
            }

            request = new SkillRegistryPullRequest(_pending[0], _chunkIndex);
            _inFlight = true;
            _lastActivityAt = now;
            return SkillRegistryTickAction.RequestDefinition;
        }

        /// <summary>清单到达：聚合哈希一致 → 直接完成（零拉取）；否则按 diff 建拉取队列。</summary>
        public void OnManifestReply(SkillRegistryManifest server, float now)
        {
            _inFlight = false;
            _lastActivityAt = now;
            RetryCount = 0;
            _chunks.Clear();
            _chunkIndex = 0;
            _chunkCount = 0;

            ServerManifest = server;
            ServerDefVersion = server != null ? server.DefVersion : 0;
            ServerAggregateHash = server != null ? (server.AggregateHash ?? "") : "";
            VersionRegression = server != null && ServerDefVersion < ClientDefVersion;

            Diff = SkillRegistryManifestRules.Diff(LocalManifest, server);
            _pending.Clear();
            if (server == null || !Diff.RequiresPull)
            {
                Stage = SkillRegistrySyncStage.Completed;
                LastErrorZh = "";
                return;
            }
            for (int i = 0; i < Diff.NeedPull.Count; i++) _pending.Add(Diff.NeedPull[i]);
            Stage = SkillRegistrySyncStage.Pulling;
        }

        /// <summary>
        /// 分块到达：只接受「当前正在拉的 id + 当前游标块」，其余（乱序/重复/超时后的迟到包）忽略，靠超时重发兜底。
        /// 收齐判据 = 「已收块数 == chunkCount」（游标连续递增，故块集不会缺漏）；末块到达时输出拼好的完整载荷
        /// （调用方再做哈希校验与解析）。
        /// </summary>
        public bool OnChunkReply(string skillId, int chunkIndex, int chunkCount, byte[] chunk, float now, out byte[] completedPayload)
        {
            completedPayload = null;
            if (Stage != SkillRegistrySyncStage.Pulling) return false;
            if (_pending.Count == 0 || !string.Equals(skillId, _pending[0], StringComparison.Ordinal)) return false;
            if (chunk == null || chunkCount <= 0 || chunkIndex < 0 || chunkIndex >= chunkCount) return false;
            if (chunkIndex != _chunkIndex) return false;

            if (_chunkIndex == 0)
            {
                _chunkCount = chunkCount;
                _chunks.Clear();
            }
            else if (_chunkCount != chunkCount)
            {
                Fail("分块总数在传输中变化（" + _chunkCount.ToString(CultureInfo.InvariantCulture)
                     + " → " + chunkCount.ToString(CultureInfo.InvariantCulture) + "）");
                return false;
            }

            _chunks.Add(chunk);
            _inFlight = false;
            _lastActivityAt = now;
            _chunkIndex++;

            if (_chunkIndex < _chunkCount) return false;

            byte[] joined;
            bool ok = SkillRegistryChunker.TryJoin(_chunks, out joined);
            _chunks.Clear();
            _chunkIndex = 0;
            if (!ok)
            {
                Fail("分块拼接失败（" + skillId + "）");
                return false;
            }
            completedPayload = joined;
            return true;
        }

        /// <summary>单条目收尾（哈希校验通过 = accepted）：成功/失败都前进到下一条，避免一条坏定义卡死整轮同步。</summary>
        public void OnItemResult(string skillId, bool accepted, float now)
        {
            _lastActivityAt = now;
            _inFlight = false;
            RetryCount = 0;
            _chunks.Clear();
            _chunkIndex = 0;
            _chunkCount = 0;

            if (accepted) PulledCount++;
            else
            {
                FailedCount++;
                LastErrorZh = "定义校验失败已跳过：" + (skillId ?? "");
            }

            // 队列头就是当前条目（乱序/延迟包在 OnChunkReply 已被拒），此处出队即前进；
            // 若传入的 skillId 已不是队头（并发迟到），仍前进一格，避免整轮卡在同一条上。
            if (_pending.Count > 0) _pending.RemoveAt(0);

            if (_pending.Count == 0)
            {
                Stage = SkillRegistrySyncStage.Completed;
                if (FailedCount > 0) LastErrorZh = "同步完成但 " + FailedCount.ToString(CultureInfo.InvariantCulture) + " 条定义被跳过";
            }
        }

        /// <summary>传输层直接报错（发包异常等）：计入重试，超限失败收敛。</summary>
        public void OnTransportFailure(float now)
        {
            _inFlight = false;
            _lastActivityAt = now;
            RetryCount++;
            if (RetryCount > _maxRetries) Fail("同步请求发送失败（已重试 " + _maxRetries.ToString(CultureInfo.InvariantCulture) + " 次）");
        }

        public void Reset()
        {
            Stage = SkillRegistrySyncStage.Idle;
            ServerManifest = null;
            Diff = null;
            ServerDefVersion = 0;
            ServerAggregateHash = "";
            VersionRegression = false;
            PulledCount = 0;
            FailedCount = 0;
            RetryCount = 0;
            LastErrorZh = "";
            _pending.Clear();
            _chunks.Clear();
            _inFlight = false;
            _chunkIndex = 0;
            _chunkCount = 0;
            _lastActivityAt = float.NegativeInfinity;
        }

        private void Fail(string reasonZh)
        {
            Stage = SkillRegistrySyncStage.Failed;
            _inFlight = false;
            _chunks.Clear();
            LastErrorZh = reasonZh ?? "";
        }

        /// <summary>
        /// 14 单周期重拉（纯客户端行为，零新协议）：Completed 后允许重开一轮；R5（§7.1）Failed 也允许重开——
        /// 首同步失败不再整会话终态（Failed 无在途状态可丢，重开=重新请求清单，恢复后快照随新清单重建）。
        /// 服务器写完定义后客户端周期重拉清单（默认 60s 一次），拉到的定义经既有 Diff/分块/校验链路下发；
        /// 重开前把本地清单与版本号推进到「上次同步到的服务器状态」（否则清单 diff 会拿旧本地库对比、
        /// ClientDefVersion 滞后会让版本协商误报「注册表被回退」）。
        /// 返回 false = 当前在同步中（Idle/ManifestPending/Pulling 不允许半路重置，防丢在途状态）。
        /// </summary>
        public bool RequestResync(SkillRegistryManifest newLocalManifest, int newClientDefVersion)
        {
            if (Stage != SkillRegistrySyncStage.Completed && Stage != SkillRegistrySyncStage.Failed) return false;
            LocalManifest = newLocalManifest;
            ClientDefVersion = newClientDefVersion < 0 ? 0 : newClientDefVersion;
            Reset();
            return true;
        }
    }

    /// <summary>
    /// 服务器权威注册表文档（世界存档侧 <c>DouluoDalu/custom_skills.json</c>）：
    /// <c>{"def_version":N,"skills":[...],"version":1}</c>——沿用阶段1 定义库的 skills/version 语义（读旧库不炸），
    /// 增补 <c>def_version</c>（注册表单调版本号，用于协商）。
    /// </summary>
    public sealed class SkillRegistryDocument
    {
        public int DefVersion { get; set; }

        public List<SkillDefV3> Definitions { get; set; } = new List<SkillDefV3>();

        public SkillRegistryManifest BuildManifest()
        {
            return SkillRegistryManifestRules.Build(Definitions, DefVersion);
        }
    }

    public static class SkillRegistryDocumentCodec
    {
        /// <summary>文档格式版本（与 <see cref="SkillDefV3.DefVersion"/> 语义不同：这是「注册表文件信封」版本）。</summary>
        public const int CurrentFormatVersion = 1;

        public static string Serialize(int defVersion, IReadOnlyList<SkillDefV3> defs)
        {
            int count = defs != null ? defs.Count : 0;
            var sb = new StringBuilder(512 + count * 512);
            sb.Append("{\"def_version\":").Append(Math.Max(0, defVersion).ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"skills\":[");
            bool first = true;
            if (defs != null)
            {
                for (int i = 0; i < defs.Count; i++)
                {
                    if (defs[i] == null) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append(SkillDefV3Json.Serialize(defs[i]));
                }
            }
            sb.Append("],\"version\":").Append(CurrentFormatVersion.ToString(CultureInfo.InvariantCulture)).Append('}');
            return sb.ToString();
        }

        /// <summary>
        /// 解析：定义数组复用 <see cref="SkillForgeLibraryCodec.TryParse"/>（未知键跳过 → 旧库/未来键都读得动），
        /// 再单独取 <c>def_version</c>（缺失 = 0）。两道走同一份文本，不做字符串切片（避免半截 JSON 误判）。
        /// </summary>
        public static bool TryParse(string json, out int defVersion, out List<SkillDefV3> defs, out string error)
        {
            defVersion = 0;
            defs = null;
            if (!SkillForgeLibraryCodec.TryParse(json, out defs, out error)) return false;
            return TryReadDefVersion(json, out defVersion, out error);
        }

        private static bool TryReadDefVersion(string json, out int defVersion, out string error)
        {
            defVersion = 0;
            error = null;
            var r = new MiniJsonReader(json);
            r.SkipWs();
            if (!r.Expect('{')) { error = r.Error; return false; }
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first && !r.Expect(',')) { error = r.Error; return false; }
                first = false;
                string key;
                if (!r.ReadString(out key)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                if (key == "def_version")
                {
                    if (!r.ReadInt(out defVersion)) { error = r.Error; return false; }
                }
                else if (!r.SkipValue())
                {
                    error = r.Error;
                    return false;
                }
            }
            return true;
        }
    }

    /// <summary>
    /// 阶段1 → 服务器权威的迁移器（申报口径）：
    /// **只在世界侧注册表文件不存在时**从本地定义库（<c>SkillForgeLibraryStore</c> 链路）导入一次；
    /// 建册后世界文件即权威，本地库后续改动不再回灌（写入路径与钳制归 14 单）。
    /// 导入按 id 去重（后者胜）、按 id 升序、跳过空 id/超长 id，并保证产出的定义条数 ≤ 上限。
    /// </summary>
    public static class SkillRegistryMigration
    {
        public sealed class Result
        {
            public Result(List<SkillDefV3> definitions, int droppedCount, int truncatedCount)
            {
                Definitions = definitions ?? new List<SkillDefV3>();
                DroppedCount = droppedCount;
                TruncatedCount = truncatedCount;
            }

            public List<SkillDefV3> Definitions { get; }

            /// <summary>被丢弃的条目数（null / 空 id / 超长 id）。</summary>
            public int DroppedCount { get; }

            /// <summary>因超出总数上限被截断的条目数。</summary>
            public int TruncatedCount { get; }
        }

        public static Result BootstrapFromLocal(IReadOnlyList<SkillDefV3> localDefs, int maxDefinitions = SkillRegistryLimits.MaxDefinitions)
        {
            int dropped;
            int truncated;
            var defs = NormalizeDefinitions(localDefs, maxDefinitions, out dropped, out truncated);
            return new Result(defs, dropped, truncated);
        }

        /// <summary>
        /// 定义集合规范化**单一入口**（迁移器首次建册、注册表文件加载、清单构建共用一套口径）：
        /// 跳空/空 id/超长 id（计入 dropped）、同 id 后者胜、按 id 升序、超出总数上限截断（计入 truncated）。
        /// 为什么单源：若「加载」与「建清单」各写一套去重规则，手改注册表里的重复 id 会让
        /// 清单哈希（最后一条）与实际下发（第一条）打架，客户端逐条哈希校验必然失败。
        /// </summary>
        public static List<SkillDefV3> NormalizeDefinitions(
            IReadOnlyList<SkillDefV3> defs,
            int maxDefinitions,
            out int dropped,
            out int truncated)
        {
            dropped = 0;
            truncated = 0;
            var byId = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);
            if (defs != null)
            {
                for (int i = 0; i < defs.Count; i++)
                {
                    var def = defs[i];
                    if (def == null) { dropped++; continue; }
                    string id = def.SkillId ?? "";
                    if (string.IsNullOrEmpty(id) || id.Length > SkillRegistryLimits.MaxSkillIdLength) { dropped++; continue; }
                    // 重复 id：后者胜（与定义库 upsert 同口径），算「合并」不算「丢弃」，故不计 dropped
                    byId[id] = def;
                }
            }

            var ids = new List<string>(byId.Keys);
            ids.Sort(StringComparer.Ordinal);
            int limit = maxDefinitions <= 0 ? SkillRegistryLimits.MaxDefinitions : maxDefinitions;
            if (ids.Count > limit)
            {
                truncated = ids.Count - limit;
                ids.RemoveRange(limit, truncated);
            }

            var list = new List<SkillDefV3>(ids.Count);
            for (int i = 0; i < ids.Count; i++) list.Add(byId[ids[i]]);
            return list;
        }
    }

    public enum SkillRegistryWriteStatus
    {
        Accepted,
        RejectedEmptyId,
        RejectedIdTooLong,
        RejectedTooLarge,
        RejectedTooMany,
        RejectedInvalid
    }

    /// <summary>
    /// 写入护栏（13a 只做传输安全边界，**不做数值/白名单钳制**——钳制本体与治理面板归 14 单）：
    /// 空 id / 超长 id / 单定义 &gt;16KB / 总数 &gt;200 一律拒收。<see cref="WriteGate"/> 是 14 单的插槽，
    /// 14 接进来即可在同一入口做 dmg_scale/radius/prefab 白名单等钳制，无需改同步链路。
    /// </summary>
    public delegate SkillRegistryWriteStatus SkillRegistryWriteGate(SkillDefV3 def, int existingCount);

    public static class SkillRegistryWriteRules
    {
        /// <summary>14 单插槽的默认实现 = 本片护栏（只卡尺寸/数量/id 形态）。</summary>
        public static SkillRegistryWriteStatus DefaultGate(SkillDefV3 def, int existingCount)
        {
            if (def == null) return SkillRegistryWriteStatus.RejectedInvalid;
            string id = def.SkillId ?? "";
            if (string.IsNullOrEmpty(id)) return SkillRegistryWriteStatus.RejectedEmptyId;
            if (id.Length > SkillRegistryLimits.MaxSkillIdLength) return SkillRegistryWriteStatus.RejectedIdTooLong;
            if (existingCount >= SkillRegistryLimits.MaxDefinitions) return SkillRegistryWriteStatus.RejectedTooMany;
            int bytes = MeasureDefinitionBytes(def);
            if (bytes > SkillRegistryLimits.MaxDefinitionBytes) return SkillRegistryWriteStatus.RejectedTooLarge;
            return SkillRegistryWriteStatus.Accepted;
        }

        /// <summary>
        /// 定义规范化 JSON 字节数。**本方法不吞异常**（与 12 单 <c>ComputeDefHash</c> 同范式）：
        /// <see cref="SkillDefV3Json.Serialize"/> 只对 NaN/Infinity 浮点抛 ArgumentException，而定义库里的定义
        /// 来自 JSON 解析（MiniJson 读不到 NaN）、编辑器数值走 TryParseNumber 拒收，脏件在源侧就被挡住；
        /// 真要抛就交给调用方的带日志 catch（14 单写入路径 / SkillSystem 定义库加载点），本层不新增静默 catch。
        /// </summary>
        public static int MeasureDefinitionBytes(SkillDefV3 def)
        {
            if (def == null) return 0;
            return new UTF8Encoding(false).GetByteCount(SkillDefV3Json.Serialize(def));
        }

        public static SkillRegistryWriteStatus ValidateWrite(SkillDefV3 def, int existingCount, SkillRegistryWriteGate gate)
        {
            return (gate ?? DefaultGate)(def, existingCount);
        }

        /// <summary>
        /// 服务器侧 upsert（14 单写入口的落盘前校验）：返回 Accepted 时 definitions 已被就地更新、defVersion 递增。
        /// 本片只做内存态 + 由调用方持久化，不做 RPC（登录/权限/钳制归 14 单）。
        /// </summary>
        public static SkillRegistryWriteStatus TryUpsert(
            List<SkillDefV3> definitions,
            SkillDefV3 def,
            SkillRegistryWriteGate gate,
            ref int defVersion)
        {
            if (definitions == null) return SkillRegistryWriteStatus.RejectedInvalid;
            int existing = -1;
            for (int i = 0; i < definitions.Count; i++)
            {
                if (definitions[i] != null && string.Equals(definitions[i].SkillId, def != null ? def.SkillId : null, StringComparison.Ordinal))
                {
                    existing = i;
                    break;
                }
            }
            int countForGate = existing >= 0 ? definitions.Count : definitions.Count + 1;
            var status = ValidateWrite(def, countForGate, gate);
            if (status != SkillRegistryWriteStatus.Accepted) return status;

            if (existing >= 0) definitions[existing] = def;
            else definitions.Add(def);
            defVersion = Math.Max(defVersion, 0) + 1;
            return status;
        }

        /// <summary>
        /// 服务器侧下架移除纯函数（v3.2 第 6 步）：按 skill_id 精确删除条目并递增 def_version。
        /// 移除本身不设闸（房主治理面板操作，权限门禁在调用方）；清单重建/落盘由调用方负责（同 TryUpsert 口径）。
        /// 未命中/空 id 不递增版本号（拒收与移除同一原则：未变不 bump）。
        /// </summary>
        public static SkillRegistryRemoveStatus TryRemove(List<SkillDefV3> definitions, string skillId, ref int defVersion)
        {
            if (definitions == null || string.IsNullOrEmpty(skillId)) return SkillRegistryRemoveStatus.Invalid;
            for (int i = 0; i < definitions.Count; i++)
            {
                if (definitions[i] != null && string.Equals(definitions[i].SkillId, skillId, StringComparison.Ordinal))
                {
                    definitions.RemoveAt(i);
                    defVersion = Math.Max(defVersion, 0) + 1;
                    return SkillRegistryRemoveStatus.Removed;
                }
            }
            return SkillRegistryRemoveStatus.NotFound;
        }
    }

    /// <summary>服务器侧下架移除结果（v3.2 第 6 步：房主事后下架）。</summary>
    public enum SkillRegistryRemoveStatus
    {
        Removed,
        NotFound,
        Invalid
    }

    /// <summary>
    /// v3.2 第 6 步：空册/快照播放判定（设计稿 §7.1）。
    /// 快照语义：<c>null</c> = 无快照（单机/联机首同步完成前）→ 本地定义库权威，一律放行（现状零回归）；
    /// 非 null = 服务器注册表 skill_id 集合 → 不在集合的定义**不可施放/不参与获取**
    /// （服务器空册 = 空集合 = 全部禁止；本地作品保留只读、单机可用）。
    /// 与 13a「空册不覆盖」是两条并排规则：不覆盖保文件，本类保玩法（实现处并排写注释防误改）。
    /// </summary>
    public static class SkillRegistryPlayRules
    {
        /// <summary>单条判定：快照 null → 放行；快照含 id → 放行；否则禁止。</summary>
        public static bool IsPlayable(string skillId, ISet<string> snapshot)
        {
            return snapshot == null || snapshot.Contains(skillId ?? "");
        }

        /// <summary>
        /// 施放闸判据（单源，lbag-I）：是否**需要**过世界注册表校验 ⇔ 是自定义来源且不是内置来源。
        /// <para>为什么内置来源要豁免：世界注册表快照 `custom_skills.json` **恒不含内置 id**（刻意设计，见
        /// <see cref="FilterDefsBySnapshot"/> 上方口径）⇒ 若把内置定义也喂进 <see cref="IsPlayable"/>，
        /// 任何带自定义技能的世界里内置整库都会被判 RegistryMissing（单机正常、一联机技能全废）。
        /// 快照 null（单机 / 联机首同步前）时本函数返回什么都不改变结果——<see cref="IsPlayable"/> 对 null 恒放行。</para>
        /// <para>为什么宿主必须调本函数而不是自写 <c>looksCustom &amp;&amp; !fromBuiltin</c>：两个入参的真源在别处
        /// （<c>SkillDefRefRules.LooksCustom</c> / 宿主 <c>s_builtinSkillIds</c>），闸门条件若在宿主另写一份，
        /// 日后改判据就会出现「一处改一处不改」的分叉。</para>
        /// </summary>
        public static bool RequiresRegistry(bool looksCustom, bool fromBuiltin)
        {
            return looksCustom && !fromBuiltin;
        }

        /// <summary>
        /// 内置来源 id 集合（lbag-I）：内置库全部 id **减去**用户库 id ⇒ 剩下的才是「这条定义真的是随包内置」。
        /// <para>减法是「同名用户胜」的同一裁决（<see cref="SkillBaselineMerge.Merge"/> 的原位替换、
        /// <see cref="SkillDefinitionLookupRules.Prefer"/> 的回查优先级都是用户优先）：被用户覆盖的 id 来源判**用户**，
        /// 必须继续受注册表闸约束——不能凭「内置库里也有同名」白拿豁免。</para>
        /// <para>入参须是**合并层真正吃的那两份列表**：<paramref name="userDefs"/> 应当是已经过
        /// <see cref="FilterDefsBySnapshot"/> 的那一份——客机联机时快照外的本地覆盖会被整条滤掉、合并层实际回落内置版本，
        /// 此时该 id 的来源确实是内置（豁免成立，与宿主「客机按快照回落内置版本」日志同一口径）。</para>
        /// <para>纯函数：不读盘、不打日志、无静态状态；返回**新** <see cref="HashSet{T}"/>（Ordinal，与全仓 skill_id
        /// 口径一致）；null 元素与空 id 一律跳过（与 Build 的 seenIds 同口径：空 id 不参与任何同名判定）。</para>
        /// </summary>
        public static HashSet<string> BuiltinSourceIds(IEnumerable<SkillDefV3> builtinDefs, IEnumerable<SkillDefV3> userDefs)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (builtinDefs != null)
            {
                foreach (SkillDefV3 def in builtinDefs)
                {
                    if (def != null && !string.IsNullOrEmpty(def.SkillId)) ids.Add(def.SkillId);
                }
            }
            if (userDefs != null)
            {
                foreach (SkillDefV3 def in userDefs)
                {
                    if (def != null && !string.IsNullOrEmpty(def.SkillId)) ids.Remove(def.SkillId);
                }
            }
            return ids;
        }

        /// <summary>
        /// B7（D10 / spec §7.2）：客机定义来源 = 服务器只读内存缓存（<see cref="SkillRegistryClientCache"/>）。
        /// 返回列表浅拷贝（快照本体不可变，不改输入）；供 <c>LoadCustomDefinitions</c> 的客机分支直接喂快照过滤。
        /// 客机分支不得改读本地用户库文件（本地库只在「保存到本地」时被写、只在自己当单机/房主时被读）。
        /// </summary>
        public static List<SkillDefV3> ClientCacheDefinitions(IEnumerable<SkillDefV3> cacheDefs)
        {
            var copy = new List<SkillDefV3>();
            if (cacheDefs != null) foreach (var d in cacheDefs) copy.Add(d);
            return copy;
        }

        /// <summary>
        /// 批量过滤（获取池构建入口用）：快照 null → 原样返回（本地库权威）；
        /// 否则只保留 id 在快照内的定义。返回新列表，不改输入。
        /// </summary>
        public static List<SkillDefV3> FilterDefsBySnapshot(IEnumerable<SkillDefV3> defs, ISet<string> snapshot)
        {
            if (snapshot == null)
            {
                var same = defs as List<SkillDefV3>;
                if (same != null) return same;
                var copy = new List<SkillDefV3>();
                if (defs != null) foreach (var d in defs) copy.Add(d);
                return copy;
            }
            var result = new List<SkillDefV3>();
            if (defs != null)
            {
                foreach (var def in defs)
                {
                    if (def != null && snapshot.Contains(def.SkillId ?? "")) result.Add(def);
                }
            }
            return result;
        }
    }

    /// <summary>
    /// 用户库合并前准入（2026-12-07 片 1′ §8 P0-1 修正 2 第二半）：**逐条过「用户库口径」lint，红件剔出并记账**。
    /// <para><b>为何必须在合并前、而且只能在合并前</b>：合并层是「同名 skill_id 用户胜 + 原位替换」
    /// （<see cref="SkillBaselineMerge.Merge"/>）——一条冒牌 id（把内置 <c>W01_A01a</c> 原样写成用户定义）会
    /// **顶掉随包内置的同名技能**；而 <c>SkillCustomGrantRegistry.Build</c> 走的 lint 选项**不开**
    /// <see cref="SkillDefLintOptions.RejectBaselineVariantShape"/>（开了会把内置 1082 条带后缀 id 逐条拒载，池直接清零），
    /// 所以 Build 看不见这一面。也不能给 Build 传「内置 id 豁免集」——同名用户胜会让豁免连冒牌货一起放行
    /// （§8 P0-1 修正 5）。</para>
    /// <para><b>为何非 id 面的红也一并拒</b>：本层选项与 Build 缺省选项**同源同值**（都是
    /// <see cref="SkillGovernanceRules.LintOptions(SkillGovernanceLimitValues, bool)"/> 的双参形态 + 同一份治理阈值），
    /// 差别只在多开一道剥后缀形态红 ⇒ 这里提前拒收的其它红件本来也会被 Build 的 lint 门拒收，
    /// 不改变池的接受面，只是把诊断提前到合并前、并入同一条日志。</para>
    /// <para>纯函数：不读盘、不打日志、无静态状态；返回**新**列表，不改输入（与 <see cref="SkillRegistryPlayRules.FilterDefsBySnapshot"/> 同口径）。</para>
    /// </summary>
    public static class SkillUserLibraryAdmission
    {
        /// <summary>单条拒收记录（宿主只消费这三个字段拼日志；不引引擎、不带异常）。</summary>
        public sealed class Rejection
        {
            public Rejection(string skillId, string code, string reasonZh)
            {
                SkillId = skillId ?? "";
                Code = code ?? "";
                ReasonZh = reasonZh ?? "";
            }

            /// <summary>被拒定义的 skill_id（空 id 不进本层，由 Build 自己的空 id 诊断负责）。</summary>
            public string SkillId { get; }

            /// <summary>第一条红码（<c>SkillDefV3Lint</c> 的 <c>skill_id_baseline_variant_shape</c> 等）。</summary>
            public string Code { get; }

            /// <summary>人话原因（含建议修法，直接进日志）。</summary>
            public string ReasonZh { get; }
        }

        /// <summary>
        /// 用户库口径选项（单源）：治理档阈值 + 两道 id 形态红（基线形态 + 剥后缀变体形态）。
        /// <para>宿主**禁**自拼 <see cref="SkillDefLintOptions"/>：一旦有人在这里漏掉变体旗标，冒牌 id 就会在一声不响中
        /// 顶掉内置技能——本类把选项焊在入口内部，调用方无从选错。</para>
        /// </summary>
        public static SkillDefLintOptions UserLibraryLintOptions()
        {
            return SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits);
        }

        /// <summary>
        /// 逐条过用户库口径 lint，红件剔除并记入 <paramref name="rejections"/>（null 则不记）。
        /// <para>跳过两类，且**都不算拒收**（与 Build 同口径，不制造假告警）：
        /// ① <c>def == null</c> 或 skill_id 为空——本层不判 id，交给 Build 的空 id 诊断；
        /// ② <c>Enabled == false</c>——服主有意停用，本来就不进池，报「被拒」会误导。</para>
        /// </summary>
        public static List<SkillDefV3> RejectLintRed(IEnumerable<SkillDefV3> userDefs,
                                                   IList<Rejection> rejections = null)
        {
            return RejectLintRed(userDefs, UserLibraryLintOptions(), rejections);
        }

        /// <summary>
        /// 该 id 是否「基线形态」或「基线变体形态」——即**用户库定义不得占用**的那两类 id。
        /// <para>判据与两道 id 形态红卡**同源**：基线形态 = <see cref="SkillIdFormat.NormalizeStrict"/> 认得出来
        /// （<c>W01_A01</c> / <c>W01_active_1</c>）；基线变体形态 = <see cref="SkillIdFormat.StripVariantSuffix"/> 剥出
        /// 一个规范基线 id（<c>W01_A01a</c>）。剥后缀算法仍然只有 <c>SkillIdFormat</c> 里那**一份**实现，本方法只取结果。</para>
        /// <para>为何需要本方法（2026-12-07 换皮片 2′ 补审 P1-5）：准入层 <see cref="RejectLintRed"/> 对
        /// <c>Enabled == false</c> 的定义**整条放行**（服主有意停用，不刷假告警），于是片 1′ 之前落盘的
        /// 「<c>enabled=false</c> + 冒牌基线 id」存量件会隐性流到宿主各处消费面。凡「拿 id 去查/写内置同键面」
        /// 的消费点都得另补一道形态闸，共用一个判据。因纯函数、零状态，可 xUnit 直接行为面覆盖。</para>
        /// </summary>
        public static bool IsBaselineIdShape(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            return SkillIdFormat.NormalizeStrict(skillId).Length > 0
                || SkillIdFormat.StripVariantSuffix(skillId).Length > 0;
        }

        /// <summary>带显式选项的重载（仅供 xUnit 注入窄阈值；宿主一律用单参形态）。</summary>
        public static List<SkillDefV3> RejectLintRed(IEnumerable<SkillDefV3> userDefs,
                                                   SkillDefLintOptions options,
                                                   IList<Rejection> rejections = null)
        {
            var kept = new List<SkillDefV3>();
            if (userDefs == null) return kept;
            var effective = options ?? UserLibraryLintOptions();
            foreach (SkillDefV3 def in userDefs)
            {
                if (def == null) { kept.Add(def); continue; }
                if (string.IsNullOrEmpty(def.SkillId)) { kept.Add(def); continue; }
                if (!def.Enabled) { kept.Add(def); continue; }

                SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, effective);
                if (report.CanSave) { kept.Add(def); continue; }

                if (rejections != null) rejections.Add(DescribeRejection(def, report));
            }
            return kept;
        }

        /// <summary>第一条红 ⇒ 拒收记录（红码 + 原因 + 建议；多条红只报首条，防日志刷屏）。</summary>
        private static Rejection DescribeRejection(SkillDefV3 def, SkillDefLintReport report)
        {
            for (int i = 0; i < report.Issues.Count; i++)
            {
                SkillDefLintIssue issue = report.Issues[i];
                if (issue.Severity != SkillDefLintSeverity.Red) continue;
                string reason = "（" + issue.Code + "）" + issue.Message
                    + (string.IsNullOrEmpty(issue.Suggestion) ? "" : "；建议：" + issue.Suggestion);
                return new Rejection(def.SkillId, issue.Code, reason);
            }
            return new Rejection(def.SkillId, "", "lint 红（无红码细节）");
        }
    }

    /// <summary>
    /// v3.2 第 6 步：玩家投稿 RPC 协议纯规则（客机上行技能定义 → 服务器治理闸 → 入册/拒绝回执）。
    /// 载荷 = 规范化定义 JSON（与 13a 定义拉取同源 <see cref="SkillDefV3Json.Serialize"/>，
    /// 单定义 ≤<see cref="SkillRegistryLimits.MaxDefinitionBytes"/>）；回执按 kind 区分、字段为类型化 ZPackage 写读。
    /// 换包边界：新 RPC 名 <c>DdSkillRegistrySubmit</c>（宿主层常量 <c>SkillRegistrySyncRuntime.RpcSubmitName</c>）
    /// ——1.0 统一 bump ModVersion + 双 zip 分发，1.0 前不 bump 不装包。
    /// </summary>
    public static class SkillRegistrySubmitRules
    {
        /// <summary>投稿请求（客户端上行）：kind + 规范化定义 JSON。kind 41 保留（定稿跳号，禁占用/重排）。</summary>
        public const int KindSubmitRequest = 40;

        /// <summary>投稿受理回执（服务器下行）：kind + skill_id + def_version。</summary>
        public const int KindSubmitAccepted = 42;

        /// <summary>投稿拒绝回执（服务器下行）：kind + skill_id + 失败码 + 人话原因。</summary>
        public const int KindSubmitRejected = 43;

        /// <summary>
        /// 服务器侧投稿载荷校验（纯函数）：空/超限/解析失败/skill_id 为空一律拒绝，错误带人话。
        /// 治理闸（结构→lint（含积分硬上限 budget_over 红）→limits）不在这里——那是 <see cref="SkillGovernanceRules.Evaluate"/> 的职责，
        /// 本函数只保证「载荷能成为一个定义对象」。
        /// </summary>
        public static bool TryValidatePayload(string json, out SkillDefV3 def, out string error)
        {
            def = null;
            error = "";
            if (string.IsNullOrEmpty(json))
            {
                error = "投稿载荷为空";
                return false;
            }
            int bytes = new UTF8Encoding(false).GetByteCount(json);
            if (bytes > SkillRegistryLimits.MaxDefinitionBytes)
            {
                error = "定义超上限（" + bytes.ToString(CultureInfo.InvariantCulture)
                        + "B > " + SkillRegistryLimits.MaxDefinitionBytes.ToString(CultureInfo.InvariantCulture) + "B）";
                return false;
            }
            string parseError;
            if (!SkillDefV3Json.TryDeserialize(json, out def, out parseError) || def == null)
            {
                error = string.IsNullOrEmpty(parseError) ? "定义解析失败" : parseError;
                return false;
            }
            if (string.IsNullOrEmpty(def.SkillId))
            {
                error = "定义缺少 skill_id";
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// 世界存档侧注册表路径（纯字符串运算，不含原版 API）：
    /// 传入原版 <c>World.GetSaveDirectory(FileSource.Local, worldName)</c> 的结果，追加 <c>DouluoDalu/custom_skills.json</c>。
    /// 空 / 非绝对路径一律返回 null（云端独占存档时 <c>Utils.GetSaveDataPath</c> 返回空串，
    /// 原版拼出的 <c>/worlds_local/&lt;世界&gt;/</c> 是相对根，落盘会写到盘符根，必须拒绝）。
    /// </summary>
    public static class SkillRegistryPaths
    {
        public const string FolderName = "DouluoDalu";
        public const string FileName = "custom_skills.json";

        /// <summary>世界注册表损坏时的保留后缀（<c>custom_skills.json.bak</c>，只在解析失败时写）。</summary>
        public const string CorruptBackupSuffix = ".bak";

        /// <summary>
        /// 同步前快照后缀：客户端把服务器定义覆盖写回本地定义库之前，留一份旧库。
        /// 刻意不复用 <c>.bak</c>——那是 <c>SkillForgeLibraryFile.TryLoad</c> 损坏抢救备份的名字，
        /// 两种语义都作用在「本地定义库」同一个文件上，共名会互相覆盖（抢救备份顶掉同步快照，或反之）。
        /// ⚠ 1.1.0 起客机不再覆盖写本地库（B7 / D10），本后缀不再产生新文件；旧 .presync.bak 可由玩家自行删除
        /// （常量保留：旧文件仍在玩家磁盘上，文档要能解释它）。
        /// </summary>
        public const string PresyncBackupSuffix = ".presync.bak";

        public static string ResolveRegistryPath(string worldSaveDirectory)
        {
            if (string.IsNullOrEmpty(worldSaveDirectory)) return null;
            if (!IsAbsolutePath(worldSaveDirectory)) return null;
            return Combine(worldSaveDirectory, FolderName, FileName);
        }

        /// <summary>世界注册表损坏备份路径（<c>.bak</c> 后缀）：保留原始字节供人工修复。</summary>
        public static string ResolveRegistryBackupPath(string registryPath)
        {
            return string.IsNullOrEmpty(registryPath) ? null : registryPath + CorruptBackupSuffix;
        }

        /// <summary>同步前快照路径（<c>.presync.bak</c> 后缀）：与损坏抢救 <c>.bak</c> 分名，互不覆盖。</summary>
        public static string ResolvePresyncBackupPath(string localLibraryPath)
        {
            return string.IsNullOrEmpty(localLibraryPath) ? null : localLibraryPath + PresyncBackupSuffix;
        }

        private static bool IsAbsolutePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (path[0] == '/' || path[0] == '\\') return true;                                  // Unix 绝对路径
            if (path.Length >= 3 && path[1] == ':' && (path[2] == '/' || path[2] == '\\')) return true; // Windows 盘符绝对路径（"C:x" 是盘符相对，不算）
            return false;
        }

        private static string Combine(string a, string b, string c)
        {
            string sep = (a.EndsWith("/", StringComparison.Ordinal) || a.EndsWith("\\", StringComparison.Ordinal)) ? "" : "/";
            return a + sep + b + "/" + c;
        }
    }
}
