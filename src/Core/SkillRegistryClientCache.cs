using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // B1（2026-12-18，mp-world-store spec §7.2 / D10 / D14）：客机只读内存缓存（纯内存表 + 纯判据）。
    //
    // 要治的缺陷：客机进服同步时服务器注册表会覆盖写客机本地用户库（.presync.bak 备份）⇒
    // 「朋友进你世界、他自己的自定义技能库被冲掉」。
    // 新设计：客机拉到的定义只进本内存缓存（走了不带、不写文件）；只有玩家在 UI 里显式点「保存到本地」
    // 才写本地库（B7 批）。本地库与内存缓存是两个来源，不能合并读。
    //
    // 四条守卫（服务器空册 / 路径不可用 / 有失败条 / 组装不齐）保留语义，只是「不覆盖写」变成「不填缓存」。
    // 本类零 catch / 零 IO，可离线 xUnit 直测。
    // ============================================================================================

    /// <summary>不可变的客机只读定义缓存快照（由宿主持有单例；B7 批在 ApplyClientCache 处替换）。</summary>
    public sealed class SkillRegistryClientCache
    {
        private readonly Dictionary<string, SkillDefV3> _byId;

        /// <summary>空缓存（未同步 / 守卫拦下 / 清空时）。</summary>
        public static readonly SkillRegistryClientCache Empty =
            new SkillRegistryClientCache(new List<SkillDefV3>(), 0, "", false);

        public IReadOnlyList<SkillDefV3> Definitions { get; }
        public int DefVersion { get; }
        public string AggregateHash { get; }
        public bool Ready { get; }

        private SkillRegistryClientCache(List<SkillDefV3> defs, int defVersion, string aggregateHash, bool ready)
        {
            Definitions = defs;
            DefVersion = defVersion;
            AggregateHash = aggregateHash ?? "";
            Ready = ready;
            _byId = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 d = defs[i];
                if (d == null || string.IsNullOrEmpty(d.SkillId)) continue;
                _byId[d.SkillId] = d;   // 重复 id 后者胜（与注册表 upsert 同口径）
            }
        }

        /// <summary>由服务器定义集建只读快照：跳 null / 空 id；非空 ⇒ Ready=true。</summary>
        public static SkillRegistryClientCache Build(IReadOnlyList<SkillDefV3> defs, int defVersion, string aggregateHash)
        {
            var copy = new List<SkillDefV3>();
            var indexOf = new Dictionary<string, int>(StringComparer.Ordinal);
            if (defs != null)
            {
                for (int i = 0; i < defs.Count; i++)
                {
                    SkillDefV3 d = defs[i];
                    if (d == null || string.IsNullOrEmpty(d.SkillId)) continue;
                    int existingIndex;
                    if (indexOf.TryGetValue(d.SkillId, out existingIndex))
                    {
                        copy[existingIndex] = d;   // 重复 id 后者胜（与注册表 upsert 同口径）
                    }
                    else
                    {
                        indexOf[d.SkillId] = copy.Count;
                        copy.Add(d);
                    }
                }
            }
            return new SkillRegistryClientCache(copy, defVersion, aggregateHash, copy.Count > 0);
        }

        /// <summary>按 skill_id 精确查定义（空 id / 未命中 ⇒ false + null）。</summary>
        public bool TryGet(string skillId, out SkillDefV3 def)
        {
            def = null;
            if (string.IsNullOrEmpty(skillId)) return false;
            return _byId.TryGetValue(skillId, out def);
        }
    }
}

namespace DouluoDalu
{
    /// <summary>
    /// 四条守卫纯判据（顺序固定：空册 → 路径 → 失败条 → 组装不齐；命中即不填缓存）。
    /// 口径承接 spec §7.2 / 原 ApplyClientCache 注释（同步完成后的落盘守卫）。
    /// </summary>
    public static class SkillRegistryClientCacheRules
    {
        public const string GuardEmptyZh = "服务器定义库为空 → 不填缓存（保留本地定义库）";
        public const string GuardPathZh = "本地定义库路径不可用 → 不填缓存";
        public const string GuardFailedZh = "有定义校验失败 → 不填缓存（避免半套定义进玩法）";
        public const string GuardIncompleteZh = "定义集组装不齐 → 不填缓存";

        /// <summary>四条守卫全过才允许填缓存。</summary>
        public static bool ShouldFill(int serverDefinitionCount, bool serverPathAvailable,
                                      int failedDefinitionCount, bool assemblyComplete)
        {
            return FailureReasonZh(serverDefinitionCount, serverPathAvailable, failedDefinitionCount, assemblyComplete).Length == 0;
        }

        /// <summary>返回第一条命中的守卫人话；四条全过 ⇒ 空串。</summary>
        public static string FailureReasonZh(int serverDefinitionCount, bool serverPathAvailable,
                                             int failedDefinitionCount, bool assemblyComplete)
        {
            if (serverDefinitionCount <= 0) return GuardEmptyZh;
            if (!serverPathAvailable) return GuardPathZh;
            if (failedDefinitionCount > 0) return GuardFailedZh;
            if (!assemblyComplete) return GuardIncompleteZh;
            return "";
        }
    }
}
