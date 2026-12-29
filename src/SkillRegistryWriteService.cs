using System;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-14（L1 写入权威）定义写入服务：服务器（含单人房主）写世界注册表的唯一入口，同时是写门
    // 治理链核心管线的**单源**（写门 TryWriteDefinition / 玩家投稿链 HandleSubmitRequest 共用，
    // 防同语义两处各写）。
    // 通路：治理闸（结构 → lint（含积分硬上限 budget_over 红）→ limits）→ 内存 upsert + 落盘 + 清单重建 →
    // 客户端经「清单聚合哈希不一致 → 拉取」（周期重拉 ≤60s）自动拿到新定义。**零新 RPC**。
    // 触发方：治理面板（房主本机）/ 玩家投稿 RPC（v3.2 第 6 步已实装：DdSkillRegistrySubmit
    // kind 40 上行 / 42 受理 / 43 拒绝，服务器侧 HandleSubmitRequest 复用本服务核心管线入册）/
    // 未来 dd_* 命令。客户端不直写本服务——客机投稿经 RPC 上行，服务器侧仍走同一管线。
    //
    // 三层权威（提案 §3.1）：本服务是 L1（真权威：服务器独占写，客户端只读拉取）。
    // 不防：房主自己手改注册表文件（L2 载入净化兜底）；改过的客户端整体（L3/L3' 兜底，见各层注释）。
    // ============================================================================================

    public static class SkillRegistryWriteService
    {
        /// <summary>定义写入限速（次/分；与投稿每 peer 滑窗同一数值口径 RegistryWritesPerMinute，窗口各自独立）。</summary>
        private static SkillRateLimitWindow s_writeWindow;

        /// <summary>
        /// 写门核心管线结果（写门/投稿链共用同一份语义，防两份拒绝文案/失败码漂移）。
        /// Accepted=false 时 <see cref="FailureCode"/> + <see cref="ReasonZh"/> 是调用方回执/审计的机读码与人话。
        /// </summary>
        public sealed class WritePipelineResult
        {
            public bool Accepted;

            /// <summary>治理闸已过但 CommitServerWrite 失败（调用方审计口径：write_failed / submit_failed）。</summary>
            public bool CommitFailed;

            public SkillCastFailure FailureCode;

            public string ReasonZh = "";

            /// <summary>Accepted 时非空（积分诊断用）。</summary>
            public SkillGovernanceVerdict Verdict;
        }

        /// <summary>
        /// 写门核心管线**单源**（写门 <see cref="TryWriteDefinition"/> / 投稿链 HandleSubmitRequest 共用，防再分叉）：
        /// 限速（调用方各自滑窗，<paramref name="window"/> ref 更新；同一数值口径 RegistryWritesPerMinute）→
        /// 治理闸（结构 → lint（含积分硬上限 budget_over 红）→ limits）→ 入册（CommitServerWrite）→
        /// 服务器本地库写回（Save + Reload + ReloadCustomDefinitions 重建消费面，P1-2 闸门口径）。
        /// 审计与回执（write_*/submit_* 事件名、操作人、面板/RPC 载体）由调用方按自身口径做，本函数不审计。
        /// <para>
        /// <b>署名（<c>author</c>）也归调用方</b>，本函数不得在此覆盖：两条写入口各有自己的「实际操作者」来源
        /// （写门 = 本机 <c>Player.m_localPlayer</c>，投稿链 = 发送方 <c>peer.m_playerName</c>）。若在管线里统一按
        /// 本机玩家名覆盖，房主开服接队友投稿时会把队友的署名改成房主名字。
        /// </para>
        /// </summary>
        public static WritePipelineResult TryWriteThroughGovernance(
            SkillDefV3 def,
            ref SkillRateLimitWindow window,
            SkillGovernanceLimitValues limits)
        {
            var result = new WritePipelineResult();

            // 速率限制（L3' 同一套滑窗语义，本地写入与投稿都限速——定义写入本来就低频）
            if (!SkillRateLimitRules.Admit(ref window, Time.time, limits.RegistryWritesPerMinute, 60f))
            {
                // P2-4 销账：限速人话单源 = 失败码 Describe（面板/回执同文案）
                result.ReasonZh = SkillCastFailureRules.Describe(SkillCastFailure.RateLimited, null);
                result.FailureCode = SkillCastFailure.RateLimited;
                return result;
            }

            // 治理闸（结构 → lint（含积分硬上限 budget_over 红）→ limits）：同一入口，写门/投稿共用
            int existingCount = SkillRegistrySyncRuntime.ServerDefinitionCount;
            result.Verdict = SkillGovernanceRules.Evaluate(def, existingCount, limits);
            if (!result.Verdict.Accepted)
            {
                result.ReasonZh = SkillGovernanceRules.ComposeRejectMessage(result.Verdict);
                result.FailureCode = SkillCastFailure.RegistryRejected;
                return result;
            }

            // 入册（TryUpsert 内部再跑一次 DefaultGate 结构门；失败 = 内存态未变，防半写）
            if (!SkillRegistrySyncRuntime.CommitServerWrite(def))
            {
                result.ReasonZh = "写入服务器注册表失败（结构门拒收或落盘异常）";
                result.FailureCode = SkillCastFailure.RegistryRejected;
                result.CommitFailed = true;
                return result;
            }

            if (result.Verdict.BudgetOver)
            {
                // 【2026-12-23 尘拍板 · 积分硬上限】余额 < 0 已由治理闸 ② lint 红（budget_over）拒收 ⇒ 此支不可达；
                // 保留为纵深防御（若将来有人把 lint 注入改滑，也不放负分入册，原因同 lint 口径）。
                result.Accepted = false;
                result.FailureCode = SkillCastFailure.RegistryRejected;
                result.ReasonZh = "余额不足：剩余积分 " + result.Verdict.BudgetScore.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
                    + "（须 ≥ 0 才能保存）";
                return result;
            }

            // 服务器本地库写回 + 消费面重建（P1-2 闸门：注册表落盘不等于本地库更新——禁用会
            // 「重开面板回滚、该技照旧能抽能放」；客机投稿同样落房主本地库，房主立即入池）
            ApplyLocalLibraryChange("写回本地定义库", () => SkillForgeLibraryStore.Save(def));

            result.Accepted = true;
            return result;
        }

        /// <summary>
        /// 本地定义库变更统一收口（写入口/投稿/下架共用，消「Save/Delete+Reload+ReloadCustomDefinitions
        /// 三连」各写一份）：先执行 <paramref name="mutate"/>（Save/Delete）→ Reload 刷新内存缓存 →
        /// ReloadCustomDefinitions 重建抽签池/执行计划/显示条目。失败只告警不回滚注册表（注册表侧已生效，重启后收敛）。
        /// <para>
        /// B7（D10 / spec §7.3）：<paramref name="allowClientLocalSave"/> = 客机「保存到本地」专用放行开关
        /// （默认 false = 现状：非服务器直接返回）。true 时客机也执行 mutate + Reload（写本地用户库）；
        /// 客机定义来源只读服务器缓存 ⇒ 本地保存不进本会话玩法（ReloadCustomDefinitions 仍只读只读缓存），
        /// 保存结果只在自己开单机/当房主时被读。
        /// </para>
        /// </summary>
        public static void ApplyLocalLibraryChange(string actionZh, Action mutate, bool allowClientLocalSave = false)
        {
            try
            {
                bool isServer = ZNet.instance != null && ZNet.instance.IsServer();
                if (!isServer && !allowClientLocalSave) return;
                mutate();
                SkillForgeLibraryStore.Reload();
                SkillSystem.ReloadCustomDefinitions();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Governance] " + (actionZh ?? "本地定义库变更")
                    + "失败（注册表侧已生效，本地库重启后收敛）：" + e.Message);
            }
        }

        /// <summary>
        /// 尝试把一条定义写进服务器注册表（治理闸全过才落盘）。返回 false 时
        /// <paramref name="reasonZh"/> 是人话拒绝原因（面板/命令直接展示），<paramref name="verdict"/> 是完整判定。
        /// </summary>
        public static bool TryWriteDefinition(SkillDefV3 def, out string reasonZh, out SkillGovernanceVerdict verdict)
        {
            reasonZh = "";
            verdict = null;
            if (def == null)
            {
                reasonZh = "定义为空";
                return false;
            }

            // 服务器独占写（单人也是服务器；客机不能直写本服务——投稿经 DdSkillRegistrySubmit 上行，
            // 服务器侧 HandleSubmitRequest 复用同一核心管线 TryWriteThroughGovernance）
            try
            {
                if (ZNet.instance == null || !ZNet.instance.IsServer())
                {
                    reasonZh = "只有房主可以写入服务器定义库";
                    return false;
                }
            }
            catch (Exception e)
            {
                reasonZh = "服务器状态不可用";
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Governance] 写入门禁判定失败：" + e.Message);
                return false;
            }

            // 署名（2026-12-07 换皮片 2′ 补审 P1-1）：**房主/单人直存**这条路径此前全程不碰 Author ⇒ 从内置模板
            // 复制出来的自定义技会一直顶着模板的批处理署名（「baseline-migration」/「w22-drafts」这类账号名），
            // 玩家在库里只看到「dd_custom_xxx · baseline-migration」，不知道这条其实是自己做的。
            // 口径与客机投稿链**同一套**（`SkillRegistrySyncRuntime.HandleSubmitRequest` 对发送方 peer 名做
            // `def.Author = playerName`）：两边都写「实际操作者」。区别只在于本路径没有 peer，玩家名取自本机
            // `Player.m_localPlayer`（同一来源，见 <see cref="LocalActorName"/>）。
            // 取不到玩家名（专用服务器无本地玩家 / 无玩家上下文）⇒ **保持原 Author 不动**，不写空串——空署名在库
            // 列表里渲染成「dd_custom_x」，比留着模板署名更难追溯。
            // 位置：服务器独占写门之后（否则被拒的写也会改掉编辑区里的定义）、治理闸与入册之前（真正写库前生效）。
            string actorName = LocalActorName();
            if (!string.IsNullOrEmpty(actorName)) def.Author = actorName;

            // D26（2026-12-17）owner 盖章（服务器权威，不信任入参）：新建 skill_id 盖本机角色 ID；
            // 已有同 id 定义**保留服务器原 owner**（含空串）——治理面板启停老共享技不得把它改成房主独占。
            // 新建但取不到角色身份 ⇒ fail-closed 拒写（写空 owner 会变成全服共享，比拒绝更糟）。
            // 位置：署名之后、治理闸与入册之前（真正写库前生效）。
            string existingOwnerId;
            bool exists = SkillRegistrySyncRuntime.TryGetServerDefinitionOwner(def.SkillId, out existingOwnerId);
            string actorOwnerId = SkillOwnerIdentity.LocalOwnerId();
            if (!exists && string.IsNullOrEmpty(actorOwnerId))
            {
                reasonZh = "无法识别本机角色身份（玩家尚未就绪），请进入游戏后再保存";
                return false;
            }
            def.OwnerId = SkillOwnerStampRules.Resolve(exists, existingOwnerId, actorOwnerId);

            var limits = SkillGovernanceConfig.Limits();
            var result = TryWriteThroughGovernance(def, ref s_writeWindow, limits);
            verdict = result.Verdict;
            if (!result.Accepted)
            {
                reasonZh = result.ReasonZh;
                // P2-4 销账：审计 result 字段用枚举名（可机读，与投稿 RPC 同口径）
                if (result.CommitFailed)
                {
                    DdGovernanceAudit.Log("write_failed", "-", def.SkillId, def.SkillId, "failed", result.ReasonZh);
                }
                else if (result.FailureCode == SkillCastFailure.RateLimited)
                {
                    DdGovernanceAudit.Log("write_rate_limited", "-", "-", def.SkillId,
                        SkillCastFailure.RateLimited.ToString(), result.ReasonZh);
                }
                else
                {
                    DdGovernanceAudit.Log("write_rejected", "-", def.SkillId, def.SkillId,
                        SkillCastFailure.RegistryRejected.ToString(), result.ReasonZh);
                }
                return false;
            }

            DdGovernanceAudit.Log("write_accepted", "-", def.SkillId, def.SkillId, "accepted", "");

            reasonZh = "";
            return true;
        }

        /// <summary>
        /// 本机实际操作者名（房主/单人直存署名用）。取不到返回**空串**——调用方必须保持原 Author 不动。
        /// <para>取法照抄现成写法（<c>AdminPanel.LocalPlayerName</c> 与本文件同源：<c>Player.m_localPlayer</c> +
        /// <c>GetPlayerName()</c>，异常收口成告警），不新造第二条玩家名来源。与客机投稿链
        /// （<c>ZNet.instance.GetPeer(sender).m_playerName</c>）指向同一个玩家名字段，只是本机没有 peer 可查。</para>
        /// </summary>
        private static string LocalActorName()
        {
            try
            {
                if (Player.m_localPlayer != null)
                {
                    string name = Player.m_localPlayer.GetPlayerName();
                    if (!string.IsNullOrEmpty(name)) return name.Trim();
                }
            }
            catch (Exception e)
            {
                // 署名失败不得阻断写入：保持原 Author 继续走治理闸，只留一条告警便于追溯
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Governance] 本地玩家名读取失败（署名保持原值）：" + e.Message);
            }
            return "";
        }
    }
}
