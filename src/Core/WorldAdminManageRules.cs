using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // B8（2026-12-18，mp-world-store spec §3.5 §3.6 / decisions P4-b / D26）：房主查看·解绑·清除
    // 三条新管理命令（dd_worldprofiles / dd_worldunbind / dd_worldpurge）的纯规则单源。
    //
    //   · dd_worldprofiles：只读列出本世界全部档案（key / token 掩码后 4 位 / trusted / 等级 / 环数 /
    //     最近上线 / 是否有冲突记录）；trusted=false 的退化档必须显眼标注 UntrustedProfileLabelZh。
    //   · dd_worldunbind <playerID>：解除绑定（写 unbound[] 留痕 + 审计），档案保留（宿主落点
    //     WorldIdentityHost.UnbindPlayer，B3 已交付）。
    //   · dd_worldpurge <playerID> confirm：删单档（档案 + 绑定，不可逆）。
    //   · dd_worldpurge token:<token> confirm：✅ P4-b 批量清除（封号语义）——按 token 过滤后循环清掉该
    //     SteamID 名下全部角色档案（D12 同一人可持多份）；**不开新命令**（命令数 155→158）。
    //   · **合并两个 playerID 的档案明确不做**（P4-b：会造「服务器替玩家凭空变强」的合法通道，违 G1）。
    //   · 不可逆二次确认口径对齐 AdminRemoteOps.IsIrreversible / AdminRemoteRules.CheckIncomingOnTarget
    //     的 ConfirmationMissing 语义：命令末尾必须显式写 confirm，缺 confirm 只回显用法不落任何改动。
    //   · dd_worldrebind <fromPlayerID> <toPlayerID> confirm（2026-12-21 端内测试入口批）：改绑/继承，
    //     调用 WorldProfileAdminHost.Rebind（旧档成长数据搬给目标空档；旧档删、旧绑定留痕、审计 world_rebind；不可逆）。
    //     注册在 dd_worldpurge 之后，命令数 158→159（66 只读 + 93 管理）。
    //   · 零 Unity / BepInEx 依赖 ⇒ 离线 xUnit 直测。
    // ============================================================================================

    public static class WorldAdminManageRules
    {
        /// <summary>批量清除选择器前缀（P4-b：token:&lt;token&gt;）。</summary>
        public const string TokenSelectorPrefix = "token:";
        /// <summary>不可逆二次确认词（对齐 AdminRemoteOps.IsIrreversible 的 confirmed 口径）。</summary>
        public const string ConfirmToken = "confirm";
        /// <summary>dd_worldunbind 写进 unbound[] 的 reason 值。</summary>
        public const string UnbindReasonDd = "dd_worldunbind";
        /// <summary>dd_worldpurge 写进 unbound[] 的 reason 值（P5-a 两处留痕：世界侧 unbound[] + 房主本机审计）。</summary>
        public const string PurgeReasonDd = "world_purge";
        /// <summary>审计 actor（控制台命令）。</summary>
        public const string ActorConsole = "console";

        public const string UsageProfilesZh = "dd: 用法 dd_worldprofiles（只读列出本世界全部档案）";
        public const string UsageUnbindZh = "dd: 用法 dd_worldunbind <playerID>";
        public const string UsagePurgeZh = "dd: 用法 dd_worldpurge <playerID> confirm ｜ dd_worldpurge token:<token> confirm";
        public const string UsageRebindZh = "dd: 用法 dd_worldrebind <fromPlayerID> <toPlayerID> confirm";
        public const string ConfirmRequiredZh =
            "dd: dd_worldpurge 不可逆（删除档案与绑定），需二次确认：在命令末尾加 confirm 才执行";
        public const string ConfirmRebindRequiredZh =
            "dd: dd_worldrebind 不可逆（旧档成长数据搬给目标空档，旧档与旧绑定一并删除），需二次确认：在命令末尾加 confirm 才执行";
        public const string NotServerZh = "dd: 世界档案只在服务器进程（单人/房主/专用服）可管：当前不是服务器进程";
        public const string StoreNotReadyZh = "dd: 世界档案未就绪（未进世界 / 只读保护 / 损坏只读），无法查看或修改";
        public const string NothingToPurgeZh = "dd: 未找到匹配的世界档案或绑定（未删除任何内容）";
        public const string UnbindFailedZh = "dd: 解除绑定失败（该 playerID 未绑定，或世界档案只读/未就绪）";
        public const string BatchTokenUsageZh = "dd: token: 选择器缺 token 值（例 dd_worldpurge token:steam:76561198012345678 confirm）";

        /// <summary>
        /// 解析 dd_worldpurge 第 1 参：<c>token:&lt;token&gt;</c> ⇒ 批量（P4-b）；其它非空串 ⇒ 单档 playerID。
        /// 空/空白 ⇒ false。token: 后为空 ⇒ false（value 为空串，宿主回显 BatchTokenUsageZh）。
        /// </summary>
        public static bool TryParsePurgeTarget(string rawArg, out bool byToken, out string value)
        {
            byToken = false;
            value = "";
            if (string.IsNullOrWhiteSpace(rawArg)) return false;
            string raw = rawArg.Trim();
            if (raw.StartsWith(TokenSelectorPrefix, StringComparison.Ordinal))
            {
                byToken = true;
                value = raw.Substring(TokenSelectorPrefix.Length).Trim();
                return value.Length > 0;
            }
            value = raw;
            return true;
        }

        /// <summary>不可逆二次确认词判据（OrdinalIgnoreCase）。</summary>
        public static bool IsConfirmToken(string rawArg)
        {
            return !string.IsNullOrEmpty(rawArg)
                && string.Equals(rawArg.Trim(), ConfirmToken, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>按 playerID 选档案键（entry.PlayerId 精确匹配；Ordinal 升序稳定）。</summary>
        public static List<string> CollectProfileKeysByPlayerId(WorldProfileDocument doc, string playerId)
        {
            var keys = new List<string>();
            if (doc == null || doc.Profiles == null || string.IsNullOrEmpty(playerId)) return keys;
            for (int i = 0; i < doc.Profiles.Count; i++)
            {
                WorldProfileEntry e = doc.Profiles[i];
                if (e == null || string.IsNullOrEmpty(e.Key)) continue;
                if (string.Equals(e.PlayerId, playerId, StringComparison.Ordinal)) keys.Add(e.Key);
            }
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        /// <summary>按 token 选档案键（P4-b 批量清除：Token 精确匹配；Ordinal 升序稳定）。</summary>
        public static List<string> CollectProfileKeysByToken(WorldProfileDocument doc, string token)
        {
            var keys = new List<string>();
            if (doc == null || doc.Profiles == null || string.IsNullOrEmpty(token)) return keys;
            for (int i = 0; i < doc.Profiles.Count; i++)
            {
                WorldProfileEntry e = doc.Profiles[i];
                if (e == null || string.IsNullOrEmpty(e.Key)) continue;
                if (string.Equals(e.Token, token, StringComparison.Ordinal)) keys.Add(e.Key);
            }
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        /// <summary>按 token 选绑定表里的 playerID（P4-b 批量清除连带删绑定；Ordinal 升序稳定）。</summary>
        public static List<string> CollectBindingPlayerIdsByToken(WorldBindingsDocument doc, string token)
        {
            var ids = new List<string>();
            if (doc == null || doc.Bindings == null || string.IsNullOrEmpty(token)) return ids;
            for (int i = 0; i < doc.Bindings.Count; i++)
            {
                WorldBinding b = doc.Bindings[i];
                if (b == null || string.IsNullOrEmpty(b.PlayerId)) continue;
                if (string.Equals(b.Token, token, StringComparison.Ordinal)) ids.Add(b.PlayerId);
            }
            ids.Sort(StringComparer.Ordinal);
            return ids;
        }

        /// <summary>绑定表里该 playerID 的冲突记录条数（0 = 无冲突记录）。</summary>
        public static int CountConflicts(WorldBindingsDocument doc, string playerId)
        {
            if (doc == null || doc.Bindings == null || string.IsNullOrEmpty(playerId)) return 0;
            WorldBinding b = doc.Find(playerId);
            if (b == null || b.Conflicts == null) return 0;
            return b.Conflicts.Count;
        }

        // ---------------- 回显格式化单源（宿主只喂事实；格式变更只改这里） ----------------

        /// <summary>dd_worldprofiles 首行：<c>dd: worldprofiles n=2 readonly=False</c>。</summary>
        public static string FormatProfilesHeader(int profileCount, bool readOnly)
        {
            return "dd: worldprofiles n=" + profileCount.ToString(CultureInfo.InvariantCulture)
                + " readonly=" + (readOnly ? "True" : "False");
        }

        /// <summary>无档案时的行：<c>dd: wp none</c>。</summary>
        public static string FormatProfilesEmpty()
        {
            return "dd: wp none";
        }

        /// <summary>
        /// 单条档案回显（spec §3.5 字段：key / token 掩码后 4 位 / trusted / 等级 / 环数 / 最近上线 / 冲突记录）：
        /// <c>dd: wp #1 key=… token=****1234 trusted=True level=10 rings=2 last=1766000000 conflict=0 bind=1</c>；
        /// trusted=false 的退化档必须带 <c>label=该玩家档案无平台归属证明</c>（spec §3.4 第 3 步原文）。
        /// </summary>
        public static string FormatProfileLine(int ordinal, string key, string maskedToken, bool trusted,
                                               int level, int rings, string ringYears, string boneYears,
                                               long lastUnix, int conflicts, bool hasBinding)
        {
            // B9 O10（spec §10.4 第 1 条）：增环年份分布 ringYears / 魂骨年份 boneYears（空值写 "-"）。
            string hasRingYears = string.IsNullOrEmpty(ringYears) ? "-" : ringYears;
            string hasBoneYears = string.IsNullOrEmpty(boneYears) ? "-" : boneYears;
            string line = "dd: wp #" + ordinal.ToString(CultureInfo.InvariantCulture)
                + " key=" + (key ?? "")
                + " token=" + (maskedToken ?? "")
                + " trusted=" + (trusted ? "True" : "False")
                + " level=" + level.ToString(CultureInfo.InvariantCulture)
                + " rings=" + rings.ToString(CultureInfo.InvariantCulture)
                + " ringYears=" + hasRingYears
                + " boneYears=" + hasBoneYears
                + " last=" + lastUnix.ToString(CultureInfo.InvariantCulture)
                + " conflict=" + conflicts.ToString(CultureInfo.InvariantCulture)
                + " bind=" + (hasBinding ? "1" : "0");
            if (!trusted) line += " label=" + WorldIdentityRules.UntrustedProfileLabelZh;
            return line;
        }

        /// <summary>魂骨年份分布单源（O10）：<c>head:1000,torso:2000</c>（空表返回 ""；宿主喂 data.Bones）。</summary>
        public static string FormatBoneYears(IReadOnlyList<BoneEntry> bones)
        {
            if (bones == null || bones.Count == 0) return "";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < bones.Count; i++)
            {
                BoneEntry b = bones[i];
                if (b == null || string.IsNullOrEmpty(b.Slot)) continue;
                if (sb.Length > 0) sb.Append(',');
                sb.Append(b.Slot);
                sb.Append(':');
                sb.Append(b.Year.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>dd_worldunbind 结果行：<c>dd: worldunbind player=123 ok=True</c>。</summary>
        public static string FormatUnbindResult(string playerId, bool ok)
        {
            return "dd: worldunbind player=" + (playerId ?? "") + " ok=" + (ok ? "True" : "False");
        }

        /// <summary>
        /// 令牌掩码单源（spec §3.5 面板口径：只露后 4 位；短于 5 位 ⇒ 全掩）。仅用于日志/审计/面板/命令回显。
        /// 宿主 <c>WorldIdentityHost.MaskToken</c> 直接转发本方法（禁再保留第二份实现）。
        /// </summary>
        public static string MaskToken(string token)
        {
            if (string.IsNullOrEmpty(token)) return "";
            if (token.Length <= 4) return new string('*', token.Length);
            return new string('*', token.Length - 4) + token.Substring(token.Length - 4);
        }

        /// <summary>dd_worldpurge 结果行：<c>dd: worldpurge target=player:123 removedProfiles=1 removedBindings=1</c>；
        /// token: 批量目标按 <see cref="MaskToken"/> 掩码回显（不露完整 token，与审计行同口径）。</summary>
        public static string FormatPurgeResult(bool byToken, string value, int removedProfiles, int removedBindings)
        {
            string target = byToken ? (TokenSelectorPrefix + MaskToken(value)) : ("player:" + (value ?? ""));
            return "dd: worldpurge target=" + target
                + " removedProfiles=" + removedProfiles.ToString(CultureInfo.InvariantCulture)
                + " removedBindings=" + removedBindings.ToString(CultureInfo.InvariantCulture);
        }
    }
}
