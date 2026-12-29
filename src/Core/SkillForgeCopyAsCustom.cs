using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // 2026-12-07 换皮片 2′（规格 `spec-forge-reskin-2026-12-07.md` §片 2.1 + §8 P0-6）：
    // **「复制为自定义」的身份改写规则**（纯核心层，零 Unity / BepInEx / Harmony 引用）。
    //
    // 产品流程（顺序不可改，也不得合并成「一键直存」）：
    //   ① 玩家在左栏选一条模板（基线技能或原型都行）；
    //   ② 点「复制为自定义」；
    //   ③ 本层把该 def 的**身份三件**改成自定义形态（skill_id 换 `dd_custom_*`、清 variant_group /
    //      shared_for、enabled=false）；
    //   ④ 结果落**编辑区**（走换模板那套复位通路），玩家随后自己点既有的「保存到库」完成入库。
    //
    // 为什么这层必须单独存在（而不是塞进面板）：
    //   · 面板里 `SkillForgeEditing.LintForEdit(def, s_workbench.BaselineSkillIds, s_workbench.CollectLibraryDefs(),
    //     SkillForgeEditing.BudgetLintOptions())` 这个调用形态被 `tests/BatchBUiSmallTests.cs` 的「面板恰 4 处」
    //     源码锁钉死；复制若走保存链就会新增第 5 处 ⇒ 直接红。故复制不写盘、不过 `TryAuthorizeCreation`、
    //     不过 lint——权限闸 / 治理闸 / 两道 lint 全部留在玩家随后点的那次「保存到库」上（§8 P0-6-1）。
    //   · id 生成规则（来源优先级 / 字符清洗 / 防撞 / 长度）是唯一需要 xUnit 逐条断言的部分，抽到 Core 才测得了。
    //
    // 本层**刻意不做**深拷贝：深拷贝走 `SkillDefV3Json` 往返（序列化对 NaN / Infinity 抛
    // `ArgumentException`），面板已有同一套 try/catch 口径（`OnSaveAs` 快照）；在 Core 再抄一份 catch
    // 会撞 Gate b 的 catch 棘轮（新文件缺省限额 0/0，本片禁 `-UpdateBaseline`）。
    // ============================================================================================

    /// <summary>
    /// 「复制为自定义」的身份改写规则（纯函数，UI 与 xUnit 共用同一份判据）。
    /// </summary>
    public static class SkillForgeCopyAsCustom
    {
        /// <summary>自定义 id 前缀（与全仓既有口径一致：lint 建议文案、迁移脚本、示例都以它开头）。</summary>
        public const string SkillIdPrefix = "dd_custom_";

        /// <summary>
        /// 新 id 的总长上限 = **64**（比写门 <see cref="SkillRegistryLimits.MaxSkillIdLength"/> = 80 更严）。
        /// <para>
        /// 为什么取 64 而不是 80：联机演出载荷 <see cref="SkillCastVisualPayload.MaxSkillIdLength"/> 在 64 处**硬截断**
        /// id（<see cref="SkillCastVisualPayload.NormalizeSkillId"/>）。若本机 id 长到 64 之后才有差异，队友收到的
        /// 会是「同一个被截断的 id」，表现为「两边都能放但音效/演出串台」，比直接截短难查得多。
        /// 取 64 = min(写门 80, 联机载荷 64)，两个上限一次满足。
        /// </para>
        /// </summary>
        public const int MaxSkillIdLength = SkillCastVisualPayload.MaxSkillIdLength;

        /// <summary>来源全提不出 slug 时（中文名 + 非 ascii id）的基名（→ <c>dd_custom_skill_&lt;短码&gt;</c>）。</summary>
        public const string FallbackBase = "skill";

        // ============================================================================================
        // P7（2026-12-18，mp-world-store spec §7.5 / decisions §二 尘拍板）：技能 id 防撞改造。
        //   新 id = dd_custom_&lt;slug&gt;_&lt;8 位 base36 小写短码&gt;（例 dd_custom_wanjiangui_k3f9x2ab）。
        //   为什么不再用「同输入同输出 + 撞名才加 _2」：防撞范围原仅本机 ⇒ 两个玩家各自复制同一条
        //   模板（如「万剑归宗」）会得到同一个 dd_custom_* id，跨玩家必撞。加不可预测短码后跨玩家几乎不撞
        //   （36^8 = 2.82 万亿空间）。老 id 一律不动（P7：不做迁移、不动 DefHash）。
        //   不带 uid 的两个理由：①分享码/投稿时 id 干净，不泄露他人 SteamID；②作者归属由 owner_id 承载。
        // ============================================================================================

        /// <summary>短码长度（8 位 base36 ⇒ 36^8 ≈ 2.82 万亿空间）。</summary>
        public const int ShortCodeLength = 8;

        /// <summary>
        /// 撞名时重抽短码的上限（首抽 + 至多再抽 8 次）；耗尽后回落到既有 <c>_2</c>/<c>_3</c> 序号口径。
        /// </summary>
        public const int MaxShortCodeRetries = 8;

        private const string Base36 = "0123456789abcdefghijklmnopqrstuvwxyz";

        /// <summary>
        /// 短码随机源注入点（对齐 SkillSlotRules.ConfiguredMaxSlots 静态注入先例）：null ⇒ 用真随机源
        /// <see cref="CreateCryptoShortCode"/>；测试注入固定桩以锁格式/防撞回落（禁断言真随机具体值）。
        /// </summary>
        public static Func<string> ShortCodeProvider;

        /// <summary>
        /// 真随机源实现（CSPRNG：<see cref="RandomNumberGenerator"/>，零新依赖且不可预测——System.Random 默认种子
        /// 与时间相关，同秒两个玩家复制会得到相关序列，用可预测源等于自废跨玩家防撞）。
        /// 映射做拒绝采样：b &lt; 252 才取 b % 36（252 = 36×7，令 0..251 均匀覆盖 36 个字符）；b ≥ 252 丢弃重取。
        /// 模偏差对「防撞」并无安全影响（不是密钥），但拒绝采样成本约 3 行且能写成离线锁，故采用。
        /// 随机源失败一律向上抛，由宿主层带日志处理（本文件 catch 额度 0，禁新增 catch）。
        /// </summary>
        public static Func<string> CreateCryptoShortCode()
        {
            return NextCryptoShortCode;
        }

        private static string NextCryptoShortCode()
        {
            char[] chars = new char[ShortCodeLength];
            byte[] buf = new byte[ShortCodeLength];
            int filled = 0;
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                while (filled < ShortCodeLength)
                {
                    rng.GetBytes(buf);
                    for (int i = 0; i < buf.Length && filled < ShortCodeLength; i++)
                    {
                        byte b = buf[i];
                        if (b < 252) chars[filled++] = Base36[b % 36];
                    }
                }
            }
            return new string(chars);
        }

        /// <summary>取一个 8 位 base36 短码：<see cref="ShortCodeProvider"/> 优先，null ⇒ 真随机源。</summary>
        internal static string NextShortCode()
        {
            Func<string> provider = ShortCodeProvider;
            if (provider != null) return provider() ?? "";
            return NextCryptoShortCode();
        }

        /// <summary>
        /// 名字 / 源 id → id 片段（slug）。规则（确定性，无拼音表、无外部依赖）：
        /// <list type="number">
        /// <item>ASCII 字母 → 小写；数字 → 原样；下划线 → 原样保留（它是唯一合法的连接符）。</item>
        /// <item>其余**一切**字符（中文 / 全角 / 空格 / 标点 / 变音符号）整体视为分隔符：连续分隔符折叠成一个 <c>'_'</c>。
        /// 例：「火球 术！」→ <c>""</c>；「Fire Ball-2」→ <c>"fire_ball_2"</c>；「W01_A01a」→ <c>"w01_a01a"</c>。</item>
        /// <item>去掉首尾 <c>'_'</c>；结果为空串 = 「这段来源提不出可用片段」，由调用方换下一级来源。</item>
        /// </list>
        /// <para>
        /// 为什么中文**整体丢弃**而不是转拼音：Core 是 netstandard2.1 且不得新增依赖（AGENTS.md 硬约束），仓库里
        /// 没有拼音表；「猜一个近似拼写」会造出玩家和队友都看不懂、也没法复述给朋友的 id。中文名的模板走
        /// <see cref="BuildSkillId"/> 的第二级来源（模板 id，如 <c>W01_A01a</c> → <c>dd_custom_w01_a01a</c>），
        /// 仍提不出来才落到序号兜底（<c>dd_custom_skill_1</c>）——可读性由玩家自己改名字时重来一次即可。
        /// </para>
        /// </summary>
        public static string SanitizeSlug(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new StringBuilder(raw.Length);
            bool pendingSeparator = false;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    if (pendingSeparator && sb.Length > 0) sb.Append('_');
                    pendingSeparator = false;
                    sb.Append(c);
                    continue;
                }
                if (c >= 'A' && c <= 'Z')
                {
                    if (pendingSeparator && sb.Length > 0) sb.Append('_');
                    pendingSeparator = false;
                    sb.Append((char)(c - 'A' + 'a'));
                    continue;
                }
                // 下划线与其他一切字符都归「分隔符」：前者保留语义，后者被折叠成 '_'——两者在实现上是同一条路
                // （连续分隔符只落一个 '_'），这样「火 球」与「火_球」不会产出两种不同长度。
                pendingSeparator = true;
            }
            // 尾部分隔符不落盘：pendingSeparator 只在遇到下一个合法字符时才补
            return sb.ToString();
        }

        /// <summary>
        /// 由来源生成新 <c>skill_id</c>。
        /// <para>
        /// 格式：<c>dd_custom_&lt;slug&gt;_&lt;8 位 base36 短码&gt;</c>。来源优先级（逐级回落，先命中者赢）：
        /// ① 模板名 <paramref name="sourceName"/> ② 模板 <paramref name="sourceSkillId"/> ③ 基名兜底 <c>skill</c>。
        /// </para>
        /// <para>
        /// 防撞（双保险）：① 跨玩家靠 8 位随机短码（CSPRNG，见 <see cref="NextShortCode"/>）⇒ 两台机器各自复制
        /// 同一条模板得到不同 id；② 本机防撞面 <paramref name="existingIds"/> 撞名时**先重抽短码**（至多
        /// <see cref="MaxShortCodeRetries"/> 次），仍撞才回落到既有 <c>_2</c>/<c>_3</c> 序号口径（保留不删）。
        /// 签名保持不变（<see cref="ApplyCustomIdentity"/> 与面板调用点不变）。
        /// </para>
        /// <para>
        /// 长度：整套 id 钳到 <see cref="MaxSkillIdLength"/>（64）；截断只吃 slug 尾部，**短码永远完整可见**
        /// （截断后再拼后缀；若短码被截掉，队友端会收到「同一个被截断的 id」⇒ 演出串台）。
        /// </para>
        /// <para>
        /// 终止性：短码重抽次数有上限（≤ <see cref="MaxShortCodeRetries"/> 次）⇒ 至多 9 次后落入序号循环；
        /// 序号循环每轮候选互不相同 ⇒ 至多 <c>existingIds.Count + 1</c> 轮必有一个空位（同原论证）。
        /// </para>
        /// </summary>
        public static string BuildSkillId(string sourceName, string sourceSkillId, ISet<string> existingIds)
        {
            string baseSlug = StripOwnPrefix(SanitizeSlug(sourceName));
            if (baseSlug.Length == 0) baseSlug = StripOwnPrefix(SanitizeSlug(sourceSkillId));

            if (baseSlug.Length == 0)
            {
                // 兜底基名同样带短码（新增机制下即使兜底也不撞；跨玩家各自复制中文名模板也各得不同短码）
                string shortFallback = TryShortCodeCandidate(FallbackBase, existingIds);
                if (shortFallback != null) return shortFallback;
                // 重抽耗尽 ⇒ 保留旧序号口径（同机连点复制时仍可区分）
                for (int n = 1; ; n++)
                {
                    string numbered = Compose(FallbackBase + "_" + n.ToString(CultureInfo.InvariantCulture), "");
                    if (!IsTaken(existingIds, numbered)) return numbered;
                }
            }

            string candidate = TryShortCodeCandidate(baseSlug, existingIds);
            if (candidate != null) return candidate;
            // 短码重抽耗尽 ⇒ 回落既有 _2/_3 序号口径（撞的是本机常量桩或极端巧合）
            for (int n = 2; ; n++)
            {
                string numbered = Compose(baseSlug, "_" + n.ToString(CultureInfo.InvariantCulture));
                if (!IsTaken(existingIds, numbered)) return numbered;
            }
        }

        /// <summary>首抽 + 至多重抽 <see cref="MaxShortCodeRetries"/> 次短码；全部撞名 ⇒ null（调用方回落序号）。</summary>
        private static string TryShortCodeCandidate(string slug, ISet<string> existingIds)
        {
            for (int attempt = 0; attempt <= MaxShortCodeRetries; attempt++)
            {
                string code = NextShortCode();
                string candidate = Compose(slug, "_" + code);
                if (!IsTaken(existingIds, candidate)) return candidate;
            }
            return null;
        }

        /// <summary>
        /// <b>就地</b>改写「复制出来那一份」的身份三件（调用方负责先深拷贝，本函数不克隆）：
        /// <c>skill_id</c> 换新自定义 id、清 <c>variant_group</c> 与 <c>shared_for</c>、<c>enabled = false</c>。
        /// <list type="number">
        /// <item><b>skill_id</b>：见 <see cref="BuildSkillId"/>。</item>
        /// <item><b>variant_group 清空</b>（§8 P0-6-4）：库内 126 条带变体组，整包复制会让这条自定义技**加入基线变体组抽签**
        /// （同组只授一个 ⇒ 玩家的新技会把内置的同组技挤掉），且库级视图把组级红黄记到新 id 上。</item>
        /// <item><b>shared_for 清空</b>（同上）：共享引用是「一个定义服务多个武魂」的写法，副本是玩家自己的单魂技；
        /// 若来源是共享哨兵（<c>wuhun_id=shared</c>），清空后 lint 会出 <c>shared_for_required</c> 红并给出「改回具体
        /// wuhun_id」的建议——这是**期望行为**：副本必须落到某个具体武魂，不能默默继承共享语义。</item>
        /// <item><b>enabled = false</b>（§8 P0-6-3）：顶层缺省 true，直接入库会让还没调完的副本立刻进抽签池
        /// （<c>SkillCustomGrantRegistry.Build</c> 对 enabled=false 的定义整条跳过）。玩家必须在编辑器「启用」开关
        /// 上手动打勾再保存——这是本流程唯一的人工确认点，状态栏文案会明说。</item>
        /// </list>
        /// <para>
        /// 署名 <c>author</c> 刻意不动：副本保留来源署名便于追溯出处。真正入库时由**两条写入口**各自换成实际操作者：
        /// 房主/单人直存走 <c>SkillRegistryWriteService.TryWriteDefinition</c>（本机 <c>Player.m_localPlayer</c> 名），
        /// 客机投稿走 <c>SkillRegistrySyncRuntime.HandleSubmitRequest</c>（发送方 <c>peer.m_playerName</c>）——
        /// 两条路径口径一致：落进服务器注册表/本地库的定义一律以**实际操作者**署名。
        /// </para>
        /// </summary>
        /// <returns>新的 skill_id（恒非空：来源全空也会落序号兜底）。</returns>
        /// <param name="ownerId">
        /// D26（2026-12-17）：复制者为副本盖自己的角色 ID（空/null ⇒ 清成空串，**不继承源定义的 owner**：
        /// 否则模板/离线导出会带着别人的归属痕迹）。尾部可选保持旧两参调用兼容。
        /// </param>
        public static string ApplyCustomIdentity(SkillDefV3 def, ISet<string> existingIds, string ownerId = null)
        {
            if (def == null) return "";
            // 先取来源再改写：BuildSkillId 的第二级来源就是「改写前的 skill_id」
            string id = BuildSkillId(def.Name, def.SkillId, existingIds);
            def.SkillId = id;
            def.VariantGroup = "";
            def.SharedFor = new List<string>();
            def.Enabled = false;
            // D26：副本的设计者 = 复制者（不继承源 owner）
            def.OwnerId = ownerId ?? "";
            return id;
        }

        /// <summary>
        /// 复制成功的状态栏文案（单源，面板与 xUnit 同源）：
        /// <list type="number">
        /// <item>下一动作明确：点亮「启用」→ 点「保存到库」（复制**不写盘**，见 <see cref="ApplyCustomIdentity"/>）。</item>
        /// <item><b>源技是 <c>random_variant</c></b> 时多一句人话（2026-12-07 补审 P1-4）：库内 8 条
        /// （<c>W10_A01a~d</c> / <c>W10_A05a~d</c>）靠 <c>variant_group</c> 找同组兄弟重掷元素；复制口径要清空
        /// <c>variant_group</c>（否则副本会加入基线变体组抽签，见 §8 P0-6-4），于是副本的元素**不再重掷**、
        /// 恒用自带的那个。不说明的话玩家会觉得「复制之后手气变差了」而不是「机制被固定了」。</item>
        /// </list>
        /// <para>富文本颜色与 lint 区同源（绿 = 成功；黄 = 行为差异提醒），直接进 <c>s_lintText</c>。</para>
        /// </summary>
        /// <param name="newId">复制后的新 skill_id（空则回退成前缀占位，不崩文案）。</param>
        /// <param name="sourceRandomVariant">**源**定义的 <see cref="SkillDefV3.RandomVariant"/>（不是副本的：副本该字段不动）。</param>
        /// <param name="lockedPassiveRows">
        /// C 平衡批 C2（2026-12-14）：副本是否含**暂锁**被动属性行（真源 <see cref="PassiveLockedStatRules"/>）。
        /// 含则追加一句人话——否则玩家复制后会以为「复制丢了东西/改不了」＜而不是「这行暂锁」。
        /// </param>
        public static string CopySuccessNotice(string newId, bool sourceRandomVariant, bool lockedPassiveRows = false)
        {
            string id = string.IsNullOrEmpty(newId) ? SkillIdPrefix + "…" : newId;
            var sb = new StringBuilder(id.Length + 220);
            // 文案用编辑器里真实看到的字段标签「启用」，不写 JSON 键名（enabled=false 的后果必须讲明：不进抽签池）
            sb.Append("<color=#B8E6B8>✓ 已复制为 ").Append(id)
              .Append("（未启用：启用前不进抽签池）</color>：点亮编辑器里的「启用」，再点「提交服务器」完成入库");
            if (sourceRandomVariant)
            {
                sb.Append(Lf).Append("<color=#FFD180>[黄] 原技靠变体组随机重掷元素；副本已清空变体组，元素固定为当前值</color>");
            }
            if (lockedPassiveRows)
            {
                sb.Append(Lf).Append(L.T("forge_passive_stat_locked_copy_notice"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// C 平衡批 C2：定义是否含**暂锁**被动属性行（下拉已摘 + 面板只读；真源 <see cref="PassiveLockedStatRules"/>）。
        /// 面板据此给复制提示补一句，xUnit 据此断言「不静默丢提示」。
        /// </summary>
        public static bool HasLockedPassiveStat(SkillDefV3 def)
        {
            if (def == null || def.PassiveEffects == null) return false;
            foreach (KeyValuePair<string, string> kv in def.PassiveEffects)
            {
                if (PassiveLockedStatRules.IsLockedStatWire(kv.Key)) return true;
            }
            return false;
        }

        /// <summary>换行符（与 <c>SkillForgeEditing.LfChar</c> 同一字符；本文件不引编辑器层，故自带一份常量）。</summary>
        private const char Lf = '\n';

        /// <summary>
        /// 拼 <c>前缀 + slug + 后缀</c>，并把总长钳到 <see cref="MaxSkillIdLength"/>（64）。
        /// <paramref name="suffix"/> 优先完整保留：新口径下 suffix = <c>"_" + 8 位短码</c>（恒 9 字符）⇒
        /// room = 64 − 10 − 9 = **45**（短码永远完整可见，截断只吃 slug）；序号回落时后缀更短、room 更大。
        /// slug 过长才截尾并 TrimEnd('_')；截空则用 <see cref="FallbackBase"/>。
        /// </summary>
        private static string Compose(string slug, string suffix)
        {
            if (slug == null) slug = "";
            if (suffix == null) suffix = "";
            int room = MaxSkillIdLength - SkillIdPrefix.Length - suffix.Length;
            if (room < 1) room = 1;
            string head = slug.Length > room ? slug.Substring(0, room) : slug;
            head = head.TrimEnd('_');
            if (head.Length == 0) head = FallbackBase;
            return SkillIdPrefix + head + suffix;
        }

        /// <summary>去掉来源里已经带着的 <c>dd_custom_</c> 前缀（防复制副本时叠成 <c>dd_custom_dd_custom_x</c>）。</summary>
        private static string StripOwnPrefix(string slug)
        {
            if (string.IsNullOrEmpty(slug)) return "";
            if (slug.Length > SkillIdPrefix.Length && slug.StartsWith(SkillIdPrefix, StringComparison.Ordinal))
            {
                return slug.Substring(SkillIdPrefix.Length).Trim('_');
            }
            return slug;
        }

        private static bool IsTaken(ISet<string> existingIds, string candidate)
        {
            return existingIds != null && existingIds.Contains(candidate);
        }
    }
}
