using System;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-15a 玩家创造三级权限判定纯函数 + 14 单治理闸接口钩子（纯核心层，零 Unity/BepInEx/
    // Jotunn 依赖，xUnit 直测全矩阵）。
    //
    // D3 裁决（2026-11-27 尘拍板）：
    //   · 玩家：可用不可造（默认档）；
    //   · 管理员（adminlist 成员）：可造；
    //   · 服主：可造，可配置「服主审查」（开关 cfg = SkillGovernanceConfig.CfgHostReview，语义：
    //     审查开 = 普通玩家投稿走待审队列、服主审核后才入池；审查关 = 普通玩家投稿直入池）。
    //     （forge-audit 把 v3.2 砍掉的审核队列加回来；CanSubmit 独立成字段让 UI 与服务器分叉有单一判据。）
    //
    // 纯函数与实机符号判定分离（spec 15 范围 1 要求）：实机取值（ZNet.instance.IsServer() /
    // Jotunn SynchronizationManager.PlayerIsAdmin / 开关 cfg）一律在调用点
    // （SkillForgePanel.TryAuthorizeCreation）做，本层只吃四元组纯数据、零运行时引用。
    //
    // 单人本地语义（写死并锁测试）：本机玩家 = 服主。调用点把「本机是服（IsServer()）+ 面板语境
    // 存在本地玩家」解析为 isHost=true；纯函数侧以「isHost ⇒ isServer」一致性护栏兜底：
    // 客机（!isServer）自称服主 = 矛盾输入 → 整体 fail-closed（不可用也不可造），防调用点误传
    // 或伪造。专用服（isServer=true、isHost=false）无本地玩家，面板语境不会调用本函数；若被
    // 调用（如未来控制台），非管理员且开关关 → 不可造（fail-closed 保守）。
    //
    // forge-audit §4.4 真值表（普通客机 isServer=false、isHost=false；host/单人 isServer=true、isHost=true）：
    //   场景                              | isAdmin | serverAllowsPlayerCreate(=!服主审查) | CanUse | CanCreate | CanSubmit | 提交路径
    //   矛盾输入（客机自称 host）         |  *      |  *                                   |  F     |  F        |  F        | 无（fail-closed）
    //   host / 单人                       |  *      |  *                                   |  T     |  T        |  T        | 直入池（不审自己）
    //   客机·adminlist 成员               |  T      |  *                                   |  T     |  T        |  T        | 直入池（不审自己）
    //   客机·普通玩家                     |  F      |  true（服主审查关）                  |  T     |  T        |  T        | 直入池（现状）
    //   客机·普通玩家                     |  F      |  false（服主审查开）                 |  T     |  F        |  T        | 待审队列（新）
    //   任意·源 id 命中独特技黑名单       |  *      |  *                                   |  T     |  F        |  F        | 无（CanSubmit=F，拒绝原因=锁原因）
    // ============================================================================================

    /// <summary>三级权限判定结果（CanUse/CanCreate/CanSubmit + 拒绝原因本地化键）。</summary>
    public readonly struct ForgePermissionVerdict
    {
        /// <summary>可用：工坊浏览/编辑/导入分享码/试放（D3 默认全员开放；未来 14 治理「禁用」在此收紧）。</summary>
        public readonly bool CanUse;

        /// <summary>可创造（可直入池）：提交保存直接入世界注册表（host/admin/服主审查关的普通玩家）。</summary>
        public readonly bool CanCreate;

        /// <summary>可投稿：CanCreate=false 时仍可走「待审队列」路由（forge-audit 新增；黑名单/矛盾输入为 false）。</summary>
        public readonly bool CanSubmit;

        /// <summary>拒绝原因本地化键（放行时为空串；UI 层经 L.T 落文案）。</summary>
        public readonly string ReasonKey;

        public ForgePermissionVerdict(bool canUse, bool canCreate, bool canSubmit, string reasonKey)
        {
            CanUse = canUse;
            CanCreate = canCreate;
            CanSubmit = canSubmit;
            ReasonKey = reasonKey ?? "";
        }
    }

    public static class ForgePermission
    {
        /// <summary>工坊不可用（矛盾输入 fail-closed 或实机取值异常，调用点复用）。</summary>
        public const string KeyDenied = "forge_perm_denied";

        // 注（forge-audit §4.9）：KeyNoCreate（forge_perm_no_create）已退役——CanCreate=false 不再是拒绝理由，
        // 而是「走待审队列」路由（CanSubmit=true）。拒绝只留 KeyDenied（矛盾输入）/ ForgeUniqueSkillCatalog.LockReasonKey（黑名单）。

        /// <summary>
        /// 三级权限判定 + **独特技黑名单**（片 5a / H10 / M2）：源 skill_id 命中
        /// <see cref="ForgeUniqueSkillCatalog"/> ⇒ 可浏览（CanUse）但**不可创造**（CanCreate=false），
        /// 拒绝原因为 <see cref="ForgeUniqueSkillCatalog.LockReasonKey"/>（Q13：不开放修改/复制/导出）。
        /// 拦截点 = **源 id**：复制为自定义时新 id 是 dd_custom_，必须在复制**前**用源 id 判。
        /// </summary>
        public static ForgePermissionVerdict Evaluate(bool isServer, bool isHost, bool isAdmin, bool serverAllowsPlayerCreate,
            string sourceSkillId)
        {
            ForgePermissionVerdict verdict = Evaluate(isServer, isHost, isAdmin, serverAllowsPlayerCreate);
            if (ForgeUniqueSkillCatalog.IsUnique(sourceSkillId))
            {
                // 独特技黑名单：CanCreate=false 且 CanSubmit=false（身份面禁忌延伸到投稿），拒绝原因沿用 LockReasonKey。
                return new ForgePermissionVerdict(verdict.CanUse, false, false, ForgeUniqueSkillCatalog.LockReasonKey);
            }
            return verdict;
        }

        /// <summary>
        /// 三级权限判定（纯函数，全矩阵 16 态 × CanSubmit；forge-audit §4.4）：
        ///   矛盾输入（isHost && !isServer）→ CanUse=false、CanCreate=false、CanSubmit=false（整体 fail-closed）；
        ///   其余 → CanUse=true（D3 可用恒开）；CanCreate = isHost || isAdmin || serverAllowsPlayerCreate（公式一字不改）；
        ///           CanSubmit=true（CanCreate=false 不再是拒绝理由，而是「走待审队列」路由）。
        /// 第 4 参 serverAllowsPlayerCreate 的**语义**变为「玩家可直入池（免审）＝ !服主审查」，输入来源翻转在宿主层做，本层公式不动。
        /// 拒绝只在矛盾输入（KeyDenied）时发生；放行（含 CanCreate=false 的待审路由）ReasonKey 恒为空串。
        /// </summary>
        public static ForgePermissionVerdict Evaluate(bool isServer, bool isHost, bool isAdmin, bool serverAllowsPlayerCreate)
        {
            // 一致性护栏：客机不可能同时是服主（听服/单机的服主机器 IsServer() 恒 true）。
            if (isHost && !isServer)
            {
                return new ForgePermissionVerdict(false, false, false, KeyDenied);
            }
            bool canCreate = isHost || isAdmin || serverAllowsPlayerCreate;
            return new ForgePermissionVerdict(true, canCreate, true, "");
        }
    }

    // ============================================================================================
    // 14 单治理闸接线（15a 只留钩子，v3.2 第 6 步替换为真实实现）：
    //   · 结构→lint（含积分硬上限 budget_over 红）→limits：同一入口 SkillGovernanceRules.Evaluate（写门/面板共用）；
    //   · 速率限制：创造动作的上行限速在服务器侧投稿 RPC（每 peer 滑窗）与写服务（SkillRegistryWriteService）；
    //   · 审核队列已砍（v3.2 拍板：投稿即入池 + 房主事后下架）——创造入口即过闸，无待审态。
    // 创造入口（SkillForgePanel 保存到库/另存为）已把本接口调用钉在提交前；DefaultGate 的实装
    // 即全通路生效，勿绕过该调用点。
    // ============================================================================================

    /// <summary>创造提交治理闸（15a 默认直通，v3.2 第 6 步起真实实现 = 14 写门口径）。</summary>
    public interface IForgeGovernanceGate
    {
        /// <summary>
        /// 创造提交前校验。<paramref name="def"/> 为待保存的定义（创造入口当前编辑态）。
        /// 拒绝时返回 false，<paramref name="denyReasonText"/> 为**可直接展示的人话**（非本地化键，
        /// 治理闸 ComposeRejectMessage 口径），调用方直接透出。
        /// </summary>
        bool AllowCreation(string playerName, SkillDefV3 def, out string denyReasonText);
    }

    public static class ForgeGovernanceGate
    {
        /// <summary>
        /// 默认实装（v3.2 第 6 步起）= 14 写门口径：结构→lint（含积分硬上限 budget_over 红）→limits。
        /// existingCount=0 = 客户端/编辑器预检口径（服务器投稿时用真实条目数重判）；
        /// requireCustomSkillIdShape=false：skill_id 形态红留给保存入口的治理档 lint（LintOptions(RuntimeLimits)）
        /// （另存为模板 draft 不在此拦）；预算超阈值只记不拒（G28 铁律）。
        /// </summary>
        public static readonly IForgeGovernanceGate DefaultGate = new RegistryGovernanceGate();

        private sealed class RegistryGovernanceGate : IForgeGovernanceGate
        {
            public bool AllowCreation(string playerName, SkillDefV3 def, out string denyReasonText)
            {
                denyReasonText = "";
                if (def == null)
                {
                    denyReasonText = "定义为空，无法保存";
                    return false;
                }
                var verdict = SkillGovernanceRules.Evaluate(def, 0, SkillGovernanceRules.RuntimeLimits,
                    requireCustomSkillIdShape: false);
                if (verdict.Accepted) return true;
                denyReasonText = SkillGovernanceRules.ComposeRejectMessage(verdict);
                return false;
            }
        }
    }
}
