using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;

namespace DouluoDalu
{
    // P2P 握手校验、配置同步监听、跨端 RPC 复位、状态同步与玩家 ZDO 视觉镜像（含身周魂环）
    public static class CoopSyncManager
    {
        private static bool s_initialized;
        private static bool s_worldRpcsRegistered;
        private static bool s_statusEffectsRegistered;
        private static CustomRPC s_handshakeRpc;
        private static string s_localFingerprint = "";
        private static string s_lastHandshakeResult = "未校验(单机)";
        private static float s_nextVisualSyncAt;
        private static bool s_allyBuffNonFiniteWarned;
        // C5（需求 truebody-v1 §C5）：远端玩家「本体隐藏账本」增量刷新的**独立 10Hz** 计时。
        // 为什么不复用上面的 s_nextVisualSyncAt：那是 4Hz（0.25s）镜像拍子，挂在它上面就会留
        // 0.25s 的浮空武器窗口（队友换武器的 Renderer 在这段时间里是亮的）。10Hz 与本地 A2
        //（SkillSystem.TickTrueBody 的 s_visualLedgerScanAt）共用 Core 的 ScanIntervalSeconds 常量。
        private static float s_remoteLedgerScanAt;

        private static readonly Dictionary<int, List<GameObject>> s_orbitRings = new Dictionary<int, List<GameObject>>();
        // 演出计时（false->true 边沿触发，本地与远端各自本地触发，零新增网络包）与边沿检测状态
        private static readonly Dictionary<int, float> s_orbitStartedAt = new Dictionary<int, float>();
        private static readonly Dictionary<int, bool> s_orbitSoulActiveSeen = new Dictionary<int, bool>();
        // 波 truebody-halo：真身贴背光环的**远端估算截止时刻**与上一次拍子看到的 morph 位。
        // 为何要自己记：远端只能从 dd_vis_morph 看到「0/1/2」位，看不到队友 soul.TrueBodyUntil；
        // 只能拿「首次观察到 morph==2 的时刻 + 房主锁 cfg 真身秒数」估一次（上升沿锚定）。
        // 禁每拍重算（否则 remaining 永远顶回 100%，「越接近结束转得越快」直接假掉）。
        private static readonly Dictionary<int, float> s_trueBodyHaloEndAt = new Dictionary<int, float>();
        private static readonly Dictionary<int, int> s_trueBodyHaloMorphSeen = new Dictionary<int, int>();
        // 离场清理复用的追踪 id 集（每 0.25s 清空重填，避免 tick 热路径反复 new HashSet）
        private static readonly HashSet<int> s_trackedIds = new HashSet<int>();

        // M8-13b2：最近一次 TickVisualMirror 拿到的本地 SoulState 引用（只读快照，不持有生命周期）。
        // 为何缓存：SendSkillCastVisual 在 SkillSystem.Cast 成功后立即调（SkillSystem.cs 本单只读不改），
        // 那里拿不到 soul；而 TickVisualMirror(localPlayer, localSoul) 每帧都会被 DouluoDalu 主循环调一次。
        // 缓存值不可靠时（null）不报错，只让演出载荷退回旧口径（skill_id 空 ⇒ 远端不演）。
        private static SoulState s_lastLocalSoul;

        // 片 4c-2：减速 SE 名单源升到 Core（SkillCleanseTaxonomy），本常量只是别名——
        // 驱散分类表按名字判「减速属控制」，两处各写一份字面量就会在改名时静默失配。
        public const string SlowStatusEffectName = SkillCleanseTaxonomy.SlowStatusEffectName;

        /// <summary>
        /// 13b1（D2 修复）：按标签精确驱散的远端 RPC 名。
        /// 为何另开名字而不扩 <c>DdCleanseAllyEx</c> 的参数：ZRoutedRpc 按**接收端注册的参数表**反序列化
        /// （<c>RoutedMethod&lt;T,U&gt;.Invoke</c> → <c>ZNetView.Deserialize</c>），新端注册三参而旧端只发两参时，
        /// 新端读字符串会撞 <c>EndOfStreamException</c>（ZPackage.ReadString → BinaryReader.ReadString），
        /// 在 RPC 派发路径上抛不可控；而新 RPC 名在旧端只是方法哈希未命中 → 原版静默丢弃（已 IL 取证：
        /// <c>ZRoutedRpc.HandleRoutedRPC</c> 的 <c>m_functions.TryGetValue</c> 未命中直接 return）。
        /// </summary>
        public const string RpcCleanseAllyTags = "DdCleanseAllyTags";

        /// <summary>
        /// 13b2（工单 13 范围 4）：远端自定义技演出载荷的 RPC 名。
        /// 为何另开名字而不给 <c>DdSkillCastVisual</c> 加尾字段：旧端注册的是三参强类型包
        /// （<c>Register&lt;ZDOID,int,int&gt;</c>），新端按自定义字节布局发包时旧端会按旧布局反序列化，
        /// 字段对齐一错就是 <c>EndOfStreamException</c>；新名字在旧端只是方法哈希未命中 → 静默丢弃
        /// （与 13b1 <c>DdCleanseAllyTags</c> 完全同构）。旧包同时照发，旧端的魂环浮起零退化。
        /// </summary>
        public const string RpcSkillCastVisualEx = "DdSkillCastVisualEx";

        /// <summary>
        /// 缺陷 2（联机视觉）：真身攻击模板（P2，22 只兽用怪物原版招）的远端施法动作名广播。
        /// 为何另开一条 RPC 而不复用 <c>DdSkillCastVisual</c>：那条通道靠远端按 slot 反查静态表
        /// （<c>TrueBodyCastVisualRules.TriggersForSlot</c>，只登记了 8 只 Boss 的槽 1-6），而模板招的动画名是
        /// 运行时从怪物 prefab 招池取的（含随机变体）且还包括左/右键（key=-1/-2），远端根本推不出来 ⇒
        /// 必须把本次实际播放的 trigger 名直接传过去。载荷 <c>&lt;ZDOID, string&gt;</c>（施法者 + 动画名）。
        /// **新 RPC = 换包边界**：旧端未注册此名 ⇒ 方法哈希未命中静默丢弃、不崩（远端只是不动，旧行为）；
        /// 两端必须同版本整包才能互相看到真身模板招动作。零新 ZDO 键、零 Ex 包。
        /// </summary>
        public const string RpcTrueFormAttackAnim = "DdTrueFormAttackAnim";

        /// <summary>
        /// 联机表现 C · Wave 2：施放后「事件期视觉」远端重建（弹道族 / 链跳 / 位移首尾 / 事件小特效）。
        /// 新名字分治：旧端方法哈希未命中 ⇒ 静默丢弃、不崩、零误播（不污染 DdSkillCastVisualEx 的「一次施放一包」语义）。
        /// 载荷 = ZPackage{ int kind, string payload }（kind 闭集 1..4，payload 版本化文本头 ddsfxevt1；
        /// 编解码 / 钳制 / 预算全在 Core SkillFxEventCodec，宿主收口 RemoteCastFxRuntime）。
        /// **新 RPC = 换包边界**：旧端看不到这些事件（只是少看，绝不看错）；两端必须同版本整包（发布单统一 bump）。
        /// </summary>
        public const string RpcSkillFxEvent = "DdSkillFxEvent";

        /// <summary>
        /// 伤害数字分色 · 多人全端同步（保底版乙）：结算端发完原版 <c>RPC_DamageText</c> 后额外广播这一条，
        /// 载荷 = 主元素色号（int 1..5）+ 配对键 (int textType, Vector3 pos, string text)。
        /// 接收端只染原版刚生成的那条飘字的 RGB，绝不造第二条字；配不上就过期丢弃。原版包零改动。
        /// **新 RPC = 换包边界**：旧端未注册此名 ⇒ 方法哈希未命中静默丢弃、不崩（旧端看原版白）；
        /// 注册数 33→34（泛型 32→33），发布由后续 1.2.1 发布单统一 bump。
        /// </summary>
        public const string RpcDamageNumberTint = "DdDamageNumberTint";

        /// <summary>13b2（工单 13 范围 4）：客户端→服务器的位移审计上报（上行）。</summary>
        public const string RpcDashAudit = "DdDashAudit";

        /// <summary>13b2：服务器→客户端的回拉指令（服务器判定拒绝后发；客户端执行）。</summary>
        public const string RpcDashRecall = "DdDashRecall";

        /// <summary>
        /// 13e（G43 队友技况状态位）：引导/充能短周期状态位广播（载荷 = 版本化文本七段）。
        /// 新名字分治：旧端方法哈希未命中 ⇒ 静默丢弃（与 13b1/13b2 同构），旧端体验零退化；
        /// 新端收不到旧端任何包 ⇒ 远端表恒空 ⇒ 无标签，同样零退化。换包由 13 段同批统一声明。
        /// </summary>
        public const string RpcSkillStateBit = "DdSkillStateBit";

        /// <summary>
        /// 13c（G3 他人传送）：施法者→服务器的传送请求（上行）。新名字分治：旧端方法哈希未命中 ⇒ 静默丢弃
        /// （与 13b1/13b2 同构）；传送语义下静默失效体验极差，换包由 13 段四单同批统一升 ModVersion 声明。
        /// </summary>
        public const string RpcTeleportTargetsRequest = "DdTeleportTargetsRequest";

        /// <summary>13c（G3）：服务器→目标 owner 客户端的传送投递（下行；收包只认服务器 peer）。</summary>
        public const string RpcTeleportTargetsDeliver = "DdTeleportTargetsDeliver";

        /// <summary>13c（G3）：服务器→施法者的拒绝回执（下行；收包只认服务器 peer）。</summary>
        public const string RpcTeleportTargetsResult = "DdTeleportTargetsResult";

        /// <summary>13b2：远端演出缺失定义的日志去重（同一条定义只提一句，不刷屏）。</summary>
        private static readonly HashSet<string> s_auditedMissingVisualDefs = new HashSet<string>(StringComparer.Ordinal);

        // ============================================================================================
        // M8-14（G4 同意机制 + 传送钳制）G3 留空位接单：
        //   TeleportConsentCheck 目标端门 3.5 调用（两档零换包：默认接受、每人 BindLocal 可设拒绝）。
        //   实现只读目标本人 cfg，**不需要 caster 身份**（两档设计刻意不做「仅好友/白名单」——
        //   那需要 caster 进载荷 = 协议变更 = 换包，归 G4-b 与下一次换包波合并）。
        //   签字口径照 G3 提案：null = 允许 = 旧行为；本单赋值后 cfg 缺省「接受」= 行为等价。
        // ============================================================================================
        public static Func<Player, Player, string, bool> TeleportConsentCheck = ConsentAllows;

        /// <summary>目标本人同意判定（caster 参数仅日志占位，两档设计不消费）。</summary>
        private static bool ConsentAllows(Player caster, Player target, string skillId)
        {
            if (target == null) return true;
            return !SkillGovernanceConfig.TeleportConsentRefuse();
        }

        /// <summary>M8-14：传送钳制运行时值（G3 SkillTeleportLimits 留空位接单；敌/友分档同源 SkillGovernanceConfig）。</summary>
        public static SkillGovernanceLimitValues CurrentTeleportLimits
        {
            get { return SkillGovernanceConfig.Limits(); }
        }

        public static string LocalFingerprint { get { EnsureLocalFingerprint(); return s_localFingerprint; } }
        public static string LocalFingerprintShort { get { string f = LocalFingerprint; return f.Length > 8 ? f.Substring(0, 8) : f; } }
        public static bool WorldRpcsRegistered { get { return s_worldRpcsRegistered; } }
        public static string LastHandshakeSummary { get { return s_lastHandshakeResult; } }

        public static void EnsureInitialized()
        {
            if (s_initialized) return;
            s_initialized = true;
            EnsureLocalFingerprint();

            try
            {
                s_handshakeRpc = NetworkManager.Instance.AddRPC("DdHandshake", ServerReceiveHandshake, ClientReceiveHandshake);
                SynchronizationManager.Instance.AddInitialSynchronization(s_handshakeRpc, BuildHandshakePackage);
                SynchronizationManager.OnConfigurationSynchronized += OnConfigSynced;
                DouluoPlugin.Log.LogInfo("[Coop] Initialized handshake RPC & config lock sync. fp=" + LocalFingerprintShort);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] EnsureInitialized failed: " + e.Message);
            }
        }

        public static void EnsureLocalFingerprint()
        {
            if (!string.IsNullOrEmpty(s_localFingerprint)) return;
            try
            {
                string dir = DataPaths.DataDirectory;
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                // M2 四表真源：wuhun.csv / active_skill_defs.csv / passive_skill_defs.csv / skill_presentation.csv，
                // 与 dev/build.ps1 发包白名单、dev/check.ps1 Gate e 同源（DataPaths.CoreTableFiles 是唯一清单）。
                // 全面工坊化波 0 · S5a（分叉 D8 / 规格 §7.3）：内置技能库 JSON（DataPaths.BuiltinLibraryFiles）
                // 追加在四表之后同进指纹——它是随包只读定义资产，同版本手改/漏拷必须能把进房拦下来。
                // 本地 Data/Sounds/*.wav 刻意不纳入指纹：允许玩家自行替换音效，不影响进房。
                // 顺序敏感（四表顺序 → 内置库顺序，两者各自严禁重排）：指纹输入串与 GateTool 互审、回归断言三处同源。
                var files = new List<string>(DataPaths.CoreTableFiles);
                files.AddRange(DataPaths.BuiltinLibraryFiles);
                int missingCount = 0;
                for (int i = 0; i < files.Count; i++)
                {
                    string p = !string.IsNullOrEmpty(dir) ? Path.Combine(dir, files[i]) : DataPaths.DataFile(files[i]);
                    if (!string.IsNullOrEmpty(p) && File.Exists(p))
                    {
                        map[files[i]] = File.ReadAllText(p, Encoding.UTF8);
                    }
                    else
                    {
                        missingCount++;
                        // 缺文件不静默：留痕 + fail-closed（两张包表集不一致是「朋友进不了房」的头号原因）
                        if (DouluoPlugin.Log != null)
                        {
                            DouluoPlugin.Log.LogWarning("[Coop] fingerprint input missing: " + (p ?? files[i]));
                        }
                    }
                }

                string inputList = string.Join(",", files);
                if (missingCount > 0)
                {
                    // 失败关闭：核心表/内置库缺一份即置无效指纹，让握手校验必然拦截并弹出中文提示
                    s_localFingerprint = "missing:" + missingCount;
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[Coop] fingerprint inputs=[" + inputList + "] missing=" + missingCount
                            + " -> FAIL-CLOSED (handshake will be rejected)");
                    }
                    return;
                }

                // 必须用收 `.csv` + `.json` 的新口径：旧 ComputeCoreCsvFingerprint 会把内置库 json 静默跳过（B2 缺陷）
                s_localFingerprint = HandshakeValidator.ComputeCoreDataFingerprint(map);
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[Coop] fingerprint inputs=[" + inputList + "] fp=" + s_localFingerprint + " missing=0");
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] Compute local core-data fingerprint failed: " + e.Message);
                s_localFingerprint = "error";
            }
        }

        private static ZPackage BuildHandshakePackage()
        {
            var pkg = new ZPackage();
            pkg.Write(DouluoPlugin.Version);
            pkg.Write(LocalFingerprint);
            // 13b1 指纹分层第二层（运行时定义层聚合哈希）：旧端读到这里就当包尾（只读前两个字段），
            // 新端读旧端的包则用 GetPos() < Size() 判尾巴——双向兼容，不报错。
            pkg.Write(SkillRegistrySyncRuntime.HandshakeDefinitionsAggregate);
            return pkg;
        }

        private static IEnumerator ServerReceiveHandshake(long sender, ZPackage package)
        {
            yield break;
        }

        private static IEnumerator ClientReceiveHandshake(long sender, ZPackage package)
        {
            try
            {
                if (package != null)
                {
                    string serverVer = package.ReadString();
                    string serverFp = package.ReadString();
                    // 13b1 第二层：旧端的包只有两个字段 → 读前先看游标（GetPos/Size 均为原版公开成员，IL 取证），
                    // 越界就不读，走「旧端回落」，绝不让 EndOfStreamException 把进房流程炸掉。
                    string serverDefs = "";
                    if (package.GetPos() < package.Size()) serverDefs = package.ReadString() ?? "";
                    var res = HandshakeValidator.Validate(
                        new HandshakeSnapshot { ModVersion = serverVer, CsvFingerprint = serverFp, DefinitionsAggregate = serverDefs },
                        new HandshakeSnapshot
                        {
                            ModVersion = DouluoPlugin.Version,
                            CsvFingerprint = LocalFingerprint,
                            DefinitionsAggregate = SkillRegistrySyncRuntime.HandshakeDefinitionsAggregate
                        });

                    if (!res.IsValid)
                    {
                        s_lastHandshakeResult = "校验失败: " + res.ReasonZh;
                        DouluoPlugin.Log.LogError("[Coop] Handshake rejected! " + res.ReasonZh);
                        UpgradeAlertModal.EnsureHost();
                        UpgradeAlertModal.ShowAlert(0, 1, res.ReasonZh, "联机进房校验失败 — 已拦截加入", keepAcrossDisconnect: true);
                        if (ZNet.instance != null && !ZNet.instance.IsServer())
                        {
                            var srvPeer = ZNet.instance.GetServerPeer();
                            if (srvPeer != null) ZNet.instance.Disconnect(srvPeer);
                        }
                    }
                    else
                    {
                        string shortFp = serverFp != null && serverFp.Length > 8 ? serverFp.Substring(0, 8) : (serverFp ?? "");
                        s_lastHandshakeResult = "校验通过(fp=" + shortFp + ")";
                        DouluoPlugin.Log.LogInfo("[Coop] Handshake verified: ver=" + serverVer + " fp=" + shortFp);
                        // 13b1 第二层只留证据不拒入：定义不一致 = 需要同步（定义同步 RPC 每次进世界自动协商）
                        if (res.DefinitionLayerMismatch)
                        {
                            s_lastHandshakeResult = s_lastHandshakeResult + "，定义层待同步";
                            DouluoPlugin.Log.LogInfo("[Coop] 定义层握手：" + res.DefinitionLayerSummaryZh);
                        }
                        else if (!res.DefinitionLayerCompared)
                        {
                            // 旧端（无第二层）或缺省：回落兼容，不报错也不提示（与 13a 之前行为一致）
                            DouluoPlugin.Log.LogInfo("[Coop] 定义层握手：对端未提供聚合哈希，跳过比对（旧端兼容）");
                        }
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] ClientReceiveHandshake failed: " + e.Message);
            }
            yield break;
        }

        private static void OnConfigSynced(object sender, Jotunn.Utils.ConfigurationSynchronizationEventArgs e)
        {
            try
            {
                if (DouluoPlugin.CfgRingCaps != null)
                {
                    DouluoPlugin.RingCaps = DouluoPlugin.ParseCaps(DouluoPlugin.CfgRingCaps.Value);
                }
                // M8-16：等阶称号表同步后重算 Core 注入点（房主改 Rank.* 后所有客户端同步生效）
                if (DouluoPlugin.CfgRankTitles != null || DouluoPlugin.CfgRankThresholds != null)
                {
                    DouluoPlugin.ApplyRankTitleConfig();
                }
                // M8-17：最大魂环数同步后重算 Core 注入点（房主改 Rings.MaxRings 后所有客户端同步生效；
                // 魂技键数组长度已在启动时固定，改大后需重启游戏才重建新键）
                if (DouluoPlugin.CfgMaxRings != null)
                {
                    DouluoPlugin.ApplyMaxRingsConfig();
                }
                // 数值配置批 a2（spec §20 E1/E5/E6）：房主治理 cfg 同步后**重刷运行期治理快照**。
                // Limits() 内部会同步 SkillGovernanceRules.RuntimeLimits（写门/编辑器 lint/运行期钳制共用的同一个实例）；
                // 积分额度四键与分母都是契约字段、现读 cfg，无需在此重刷（QuotaResolver / StatDenominatorResolver
                // / PassiveEffectRates.RateOverrideResolver + AlphaResolver 都是活读委托）。
                SkillGovernanceConfig.Limits();
                bool isAdmin = SynchronizationManager.Instance != null && SynchronizationManager.Instance.PlayerIsAdmin;
                DouluoPlugin.Log.LogInfo("[Coop] Configuration synchronized. Initial=" + e.InitialSynchronization + " PlayerIsAdmin=" + isAdmin);
            }
            catch (Exception ex)
            {
                DouluoPlugin.Log.LogWarning("[Coop] OnConfigSynced failed: " + ex.Message);
            }
        }

        public static void EnsureWorldRpcs()
        {
            if (s_worldRpcsRegistered || ZRoutedRpc.instance == null) return;
            try
            {
                ZRoutedRpc.instance.Register<float, float, string>("DdShareKillXp", RPC_ShareKillXp);
                ZRoutedRpc.instance.Register<float>("DdHealAlly", RPC_HealAlly);
                ZRoutedRpc.instance.Register("DdCleanseAlly", RPC_CleanseAlly);
                ZRoutedRpc.instance.Register<int, int>("DdCleanseAllyEx", RPC_CleanseAllyEx);
                // M8-13b1：按标签精确驱散（载荷 = Core 编解码的版本化文本；旧端不认识此名则静默丢弃，不崩）
                ZRoutedRpc.instance.Register<ZPackage>(RpcCleanseAllyTags, RPC_CleanseAllyTags);
                ZRoutedRpc.instance.Register<ZPackage>("DdApplyAllyBuff", RPC_ApplyAllyBuff);
                ZRoutedRpc.instance.Register<ZDOID, float, float, float, float>("DdDebuffEnemy", RPC_DebuffEnemy);
                // M2（P0-4 破甲）：跨端施加走新名字（不扩 DdDebuffEnemy 签名，老端序列化会错位）。
                // 新 RPC = 换包边界（规格 §0.5）：旧端未注册此名 ⇒ 破甲静默无效、不崩；两端必须同版本。
                ZRoutedRpc.instance.Register<ZDOID, float, float>("DdArmorBreakEnemy", RPC_ArmorBreakEnemy);
                // 批 3 · P1-4（束缚/定身）：同样走新名字（形制照 DdArmorBreakEnemy）。
                // 旧端未注册此名 ⇒ root 跨端静默无效、不崩；两端必须同版本（规格 §0.5 最高档边界）。
                ZRoutedRpc.instance.Register<ZDOID, float, float>("DdRootEnemy", RPC_RootEnemy);
                ZRoutedRpc.instance.Register<ZDOID, ZDOID, float>("DdTauntEnemy", RPC_TauntEnemy);
                ZRoutedRpc.instance.Register<ZDOID>("DdRequestLootOwn", RPC_RequestLootOwn);
                ZRoutedRpc.instance.Register<string>("DdPassiveAura", RPC_PassiveAura);
                ZRoutedRpc.instance.Register<ZPackage>("DdRegisterDamageShare", RPC_RegisterDamageShare);
                ZRoutedRpc.instance.Register<ZPackage>("DdShareDamage", RPC_ShareDamage);
                // B 波 · B5：多一个 int 档位（0=Ripen / 1=Mature）。**改的是既有 RPC 的签名，不新增 RPC 名**；
                // 旧端注册的是 <ZDOID,float> ⇒ 两端必须同版本（规格 §4.4 已登记为换包边界）。
                ZRoutedRpc.instance.Register<ZDOID, float, int>("DdFertilizePlant", RPC_FertilizePlant);
                ZRoutedRpc.instance.Register<ZDOID, int>("DdBlessPickable", RPC_BlessPickable);
                // M7-05 切片四：远端魂技释放演出同步（事件驱动、零 ZDO 键、零常驻成本）
                ZRoutedRpc.instance.Register<ZDOID, int, int>("DdSkillCastVisual", RPC_SkillCastVisual);
                // 缺陷 2（联机视觉）：真身攻击模板的远端施法动作名（新 RPC = 换包边界；两端须同版本整包）
                ZRoutedRpc.instance.Register<ZDOID, string>(RpcTrueFormAttackAnim, RPC_TrueFormAttackAnim);
                // M8-13b2：远端自定义技演出载荷（新名字分治；旧端不认识 → 原版静默丢弃）
                ZRoutedRpc.instance.Register<ZPackage>(RpcSkillCastVisualEx, RPC_SkillCastVisualEx);
                // M8-13b2：位移事后审计（客户端→服务器上行；服务器判定拒绝 → DdDashRecall 下行）
                ZRoutedRpc.instance.Register<ZPackage>(RpcDashAudit, RPC_DashAudit);
                ZRoutedRpc.instance.Register<float, float, float>(RpcDashRecall, RPC_DashRecall);
                // M8-13c（G3）：他人传送（上行请求 / 下行投递 / 拒绝回执；宿主逻辑收口在 SkillTeleportRuntime）
                ZRoutedRpc.instance.Register<ZPackage>(RpcTeleportTargetsRequest, RPC_TeleportTargetsRequest);
                ZRoutedRpc.instance.Register<ZPackage>(RpcTeleportTargetsDeliver, RPC_TeleportTargetsDeliver);
                ZRoutedRpc.instance.Register<ZPackage>(RpcTeleportTargetsResult, RPC_TeleportTargetsResult);
                // M8-13a：服务器权威定义注册表同步（哈希清单先行 + 拉取式分块载荷；单包载荷走 ZPackage 参数）
                ZRoutedRpc.instance.Register<ZPackage>(SkillRegistrySyncRuntime.RpcManifestName, RPC_SkillRegistryManifest);
                ZRoutedRpc.instance.Register<ZPackage>(SkillRegistrySyncRuntime.RpcDefinitionName, RPC_SkillRegistryDefinition);
                // M8-13e（G43）：队友技况状态位广播（引导/充能短周期状态；协议细节收口 SkillStateBitRuntime）
                ZRoutedRpc.instance.Register<ZPackage>(RpcSkillStateBit, RPC_SkillStateBit);
                // v3.2 第 6 步：玩家投稿 RPC（kind 40 上行/42 受理/43 拒绝，41 保留；客机上行定义→服务器治理闸→入册；链末位追加，新 RPC=换包边界，1.0 统一 bump+分发）
                ZRoutedRpc.instance.Register<ZPackage>(SkillRegistrySyncRuntime.RpcSubmitName, RPC_SkillRegistrySubmit);
                // A06-b（服主远程管理·阶段2）：房主↔目标客户端管理指令/回执/远程快照（单 RPC 名，kind 50~53 分派；
                // 门 1/解析/执行/审计全收口 AdminRemoteRuntime）。新 RPC = 换包边界：旧端未注册 ⇒ 静默丢弃、不崩。
                ZRoutedRpc.instance.Register<ZPackage>(AdminRemoteRuntime.RpcName, RPC_AdminRemoteOp);
                // B5（world-store spec §4.1）：权威写协议 4 条新 RPC（追加既有注册段末，不打乱行序；全 Register<ZPackage>）。
                // 新 RPC = 换包边界：旧端未注册 ⇒ 静默丢弃不崩；两端必须同版本（1.1.0 bump 时统一声明）。
                ZRoutedRpc.instance.Register<ZPackage>(WorldMutationRuntime.RpcProfileRequest, RPC_WorldProfileRequest);
                ZRoutedRpc.instance.Register<ZPackage>(WorldMutationRuntime.RpcProfileSync, RPC_WorldProfileSync);
                ZRoutedRpc.instance.Register<ZPackage>(WorldMutationRuntime.RpcMutation, RPC_WorldMutation);
                ZRoutedRpc.instance.Register<ZPackage>(WorldMutationRuntime.RpcMutationAck, RPC_WorldMutationAck);
                // 伤害数字分色 · 多人全端同步（保底版乙）：结算端额外广播「这一笔的主元素色号 + 配对键」
                // （原版 RPC_DamageText 保持零改动）。新 RPC = 换包边界：旧端未注册 ⇒ 静默丢弃不崩；
                // 追加在注册段末位（既有 33 条一行不动、不打乱行序）。载荷 = <int tint, int textType, Vector3 pos, string text>。
                ZRoutedRpc.instance.Register<int, int, Vector3, string>(RpcDamageNumberTint, RPC_DamageNumberTint);
                // 联机同步修复批（G-5 slow / G-1 stun / G-1 stagger_flat）：3 条新 RPC 追加在注册段末位（不打乱既有行序）。
                // 新 RPC = 换包边界：旧端未注册 ⇒ 静默丢弃不崩；两端必须同版本整包（发布单统一 bump）。
                ZRoutedRpc.instance.Register<ZDOID, float, float>("DdSlowEnemy", RPC_SlowEnemy);
                ZRoutedRpc.instance.Register<ZDOID, Vector3, float>("DdStunEnemy", RPC_StunEnemy);
                ZRoutedRpc.instance.Register<ZDOID, float, Vector3>("DdStaggerEnemy", RPC_StaggerEnemy);
                // 联机表现 C · Wave 2：施放后事件期视觉（1 条新 RPC = 换包边界；追加在注册段末位、置标志之前；
                // 旧端未注册 ⇒ 静默丢弃不崩；两端必须同版本整包。RPC 注册数 37 → 38）。
                ZRoutedRpc.instance.Register<ZPackage>(RpcSkillFxEvent, RPC_SkillFxEvent);
                // forge-audit §4.3：技能审核队列（1 条新 RPC 名 = 换包边界类②；kind 1-6 分派，
                // 追加在注册段末位、置标志之前、不打乱既有行序。旧端未注册 ⇒ 客机管理员的审核请求被旧服静默丢弃、
                // 不崩；两端必须同版本整包。RPC 注册数 38 → 39）。
                ZRoutedRpc.instance.Register<ZPackage>(SkillAuditQueueRuntime.RpcName, SkillAuditQueueRuntime.OnRpcAudit);
                s_worldRpcsRegistered = true;
                DouluoPlugin.Log.LogInfo("[Coop] World RPCs registered (incl. DdRegisterDamageShare/DdShareDamage/DdFertilizePlant/DdBlessPickable/DdSkillCastVisual).");
                // M8-13a：注册后紧跟一次「服务器侧建册」（进世界一次；非服务器内部直接返回）
                SkillRegistrySyncRuntime.EnsureWorldRegistry();
                // forge-audit §4.1/§4.3：审核队列建册（与注册表同目录、时机对齐 EnsureWorldRegistry；非服务器内部直接返回）
                SkillAuditQueueRuntime.EnsureWorldQueue();
                // B4（spec §6.3 / B2 移交 #1）：世界档案生命周期，时机对齐 EnsureWorldRegistry；
                // 异常由本方法既有 catch 收口（HandleHostCatch 记 world_flush_failed + fail-closed 只读）。
                if (!WorldProfileStore.IsInitialized)
                {
                    WorldProfileRuntime.MarkEnsureWorldAttempt();
                    WorldProfileStore.EnsureWorld();
                    WorldProfileRuntime.ClearEnsureWorldAttempt();
                }
            }
            catch (Exception e)
            {
                WorldProfileRuntime.HandleHostCatch(e);
                DouluoPlugin.Log.LogWarning("[Coop] EnsureWorldRpcs failed: " + e.Message);
            }
        }

        public static void ResetOnExitWorld()
        {
            if (s_worldRpcsRegistered)
            {
                s_worldRpcsRegistered = false;
                DouluoPlugin.Log.LogInfo("[Coop] World unloaded -> reset RPC registration state.");
            }
            s_lastHandshakeResult = "未校验(单机/离线)";
            s_lastLocalSoul = null;
            s_auditedMissingVisualDefs.Clear();
            ClearAllOrbitRings();
            BeastMorph.ClearAllRemote();
            // 2026-12-30 A2（队友可见）：退世界还原全部远端玩家武器光膜（不动本地单例）
            WeaponGlowFx.ClearRemoteAll();
            SpiritRingFloat.ResetAll();
            SpiritPhantom.ResetAll();
            DdAttackSlow.ClearAll();
            DdTempoScale.ClearAll();
            DdEnemyTaunt.ClearAll();
            DdEnemyStun.ClearAll();
            // 伤害数字分色 · 多人全端同步：两条配对等待队列（色号/飘字）随世界卸载整清，不留旧 TMP_Text 引用
            DamageNumberColorCoopRuntime.Reset();
            SkillSpecialHooks.ResetOnExitWorld();
            // M8-13a：注册表/同步会话随世界卸载一起清（下次进世界重新建册/重新协商）
            SkillRegistrySyncRuntime.ResetOnExitWorld();
            // forge-audit §4.1：审核队列状态随世界卸载一起清（下次进世界重新建册）
            SkillAuditQueueRuntime.ResetOnExitWorld();
            // M8-13e（G43）：远端状态表 + 发送侧状态 + 头顶标签随世界卸载整清
            SkillStateBitRuntime.ResetOnExitWorld();
            // A02（联机视觉 Tier 1）：远端领域边界圈宿主 + 待发领域账随世界卸载整清
            RemoteCastAreaRuntime.ResetOnExitWorld();
            // 联机表现 C · Wave 2：远端弹道宿主 + 事件通道预算/去重表随世界卸载整清
            RemoteCastProjectileRuntime.ResetOnExitWorld();
            RemoteCastFxRuntime.ResetOnExitWorld();
            // 联机表现 C · Wave 3：远端环绕飞剑（kind 6 零新包）与陨石岩块皮肤（kind 5）随世界卸载整清
            RemoteCastOrbitRuntime.ResetOnExitWorld();
            RemoteCastMeteorRuntime.ResetOnExitWorld();
            // 联机表现 C · Boss 真身视觉补充批：S07 槽1 陨石雨远端落点（kind 7）随世界卸载整清
            RemoteCastBossMeteorRuntime.ResetOnExitWorld();
            // B4（spec §2.6）：退世界/断线先强制落盘世界档案，再清世界档案会话态与运行期标志。
            // 异常由 DouluoDalu.Update 既有 catch 收口（HandleHostCatch 记 world_flush_failed）。
            WorldProfileRuntime.FlushOnExitWorld();
            WorldProfileStore.ResetOnExitWorld();
            WorldProfileRuntime.ResetOnExitWorldState();
        }

        public static void EnsureStatusEffects()
        {
            if (s_statusEffectsRegistered || ObjectDB.instance == null) return;
            try
            {
                int hash = SlowStatusEffectName.GetStableHashCode();
                if (ObjectDB.instance.GetStatusEffect(hash) != null)
                {
                    s_statusEffectsRegistered = true;
                    return;
                }
                var tmpl = DdBuffs.StatsTemplate();

                var se = ScriptableObject.CreateInstance<SE_DdSlow>();
                se.name = SlowStatusEffectName;
                se.m_name = L.T("dd_slow_name");
                se.m_tooltip = "魂环修炼减速";
                se.m_ttl = 4f;
                se.m_speedModifier = -0.5f;
                se.m_startMessage = "";
                se.m_stopMessage = "";
                se.m_repeatMessage = "";
                if (tmpl != null) se.m_icon = tmpl.m_icon;

                if (ItemManager.Instance != null)
                {
                    ItemManager.Instance.AddStatusEffect(new CustomStatusEffect(se, false));
                }
                if (ObjectDB.instance.GetStatusEffect(hash) == null && ObjectDB.instance.m_StatusEffects != null)
                {
                    ObjectDB.instance.m_StatusEffects.Add(se);
                }
                s_statusEffectsRegistered = ObjectDB.instance.GetStatusEffect(hash) != null;
                DouluoPlugin.Log.LogInfo("[Coop] Registered ObjectDB StatusEffect " + SlowStatusEffectName + " ok=" + s_statusEffectsRegistered);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] EnsureStatusEffects failed: " + e.Message);
            }
        }

        private static void RPC_ShareKillXp(long sender, float xp, float mastery, string monsterName)
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null || p.IsDead()) return;
                var soul = SoulState.Ensure(p);
                if (!soul.IsAwakened) return;
                if (mastery > 0f) soul.AddMastery(mastery);
                if (xp > 0f) soul.AddExp(xp);
                DouluoPlugin.Log.LogInfo("[Coop] Received shared kill xp=" + xp.ToString("0") + " mastery=" + mastery.ToString("0.##") + " from=" + monsterName);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_ShareKillXp failed: " + e.Message);
            }
        }

        private static void RPC_HealAlly(long sender, float pct)
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null || p.IsDead()) return;
                float heal = p.GetMaxHealth() * Mathf.Clamp01(pct);
                if (heal > 0f)
                {
                    p.SetHealth(Mathf.Min(p.GetMaxHealth(), p.GetHealth() + heal));
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_HealAlly failed: " + e.Message);
            }
        }

        private static void RPC_CleanseAlly(long sender)
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null || p.IsDead()) return;
                DdBuffs.RemoveSelfStats(p, SlowStatusEffectName);
                DdBuffs.RemoveSelfStats(p, "SE_DdSwordField");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_CleanseAlly failed: " + e.Message);
            }
        }

        /// <summary>
        /// 远端净化：给了标签 → 走按标签精确清的新 RPC（13b1）；没给 → 原 <c>DdCleanseAllyEx</c>（scope 全清，旧行为）。
        /// 旧端收到新 RPC 名字会静默丢弃（原版行为）—— 口径：远端净化**不生效**（不报错、不崩、也不误清）。
        /// <para><b>片 4c-2（Q16）跨端口径</b>：本条 RPC 的 scope 是整数，新档 <c>control</c>(3) / <c>dot</c>(4) 与
        /// 清踉跄（`SkillCleanseTaxonomy.IncludesStagger`：all/control）**都自动随它过网**——接收端
        /// <c>RPC_CleanseAllyEx → SkillCleanse.Apply</c> 拿到 scope 就在**对方机器上**照分类表净化（含清踉跄）。
        /// 因此**不另开 RPC / 不扩签名**：再加一条清踉跄 RPC 只会把同一件事做两遍（无收益的第二条线路）。
        /// 旧端收到 3/4 由 <c>SkillCleanseScopeWire.TryResolve</c>（Enum.IsDefined）判越界后整包丢弃 ⇒
        /// 「远端不生效」而不是「误清」；换包边界因此是**单向兼容**（新端→旧端降级，不反向）。</para>
        /// <para><b>已登记限制</b>：远端**敌方**（他机权威的生物）清不到踉跄——`m_staggerDamage` 在他机实例上；
        /// 只有本机权威目标 + 盟友 RPC 两条路可清。</para>
        /// </summary>
        public static void SendCleanseAlly(long peerId, SkillCleanseScope scope, int count, IReadOnlyList<string> tagFilter = null)
        {
            if (peerId == 0L || ZRoutedRpc.instance == null) return;
            try
            {
                if (tagFilter == null || tagFilter.Count == 0)
                {
                    ZRoutedRpc.instance.InvokeRoutedRPC(peerId, "DdCleanseAllyEx", SkillCleanseScopeWire.ToRaw(scope), count);
                    return;
                }
                var pkg = new ZPackage();
                pkg.Write(SkillCleanseTagPayload.Serialize(SkillCleanseScopeWire.ToRaw(scope), count, tagFilter));
                ZRoutedRpc.instance.InvokeRoutedRPC(peerId, RpcCleanseAllyTags, pkg);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] SendCleanseAlly failed: " + e.Message);
            }
        }

        /// <summary>按标签精确驱散（13b1）：载荷版本不认 / 段数不对 / 无标签 → **整包丢弃且不退回 scope 全清**。</summary>
        private static void RPC_CleanseAllyTags(long sender, ZPackage pkg)
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null || p.IsDead()) return;
                if (pkg == null) return;

                int scopeRaw;
                int count;
                List<string> tags;
                string error;
                if (!SkillCleanseTagPayload.TryParse(pkg.ReadString(), out scopeRaw, out count, out tags, out error))
                {
                    DouluoPlugin.Log.LogWarning("[Coop] RPC_CleanseAllyTags 包不可用，已丢弃：" + (error ?? ""));
                    return;
                }
                SkillCleanseScope scope;
                if (!SkillCleanseScopeWire.TryResolve(scopeRaw, out scope))
                {
                    DouluoPlugin.Log.LogWarning("[Coop] RPC_CleanseAllyTags scope 越界，已丢弃：" + scopeRaw);
                    return;
                }
                int removed = SkillCleanse.Apply(p, scope, count, tags);
                DouluoPlugin.Log.LogInfo("[Coop] 按标签驱散 " + removed + " 条（标签 " + string.Join("+", tags) + "）");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_CleanseAllyTags failed: " + e.Message);
            }
        }

        private static void RPC_CleanseAllyEx(long sender, int scopeRaw, int count)
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null || p.IsDead()) return;
                // 13b2（闸门 #1/#3）：越界 scope 一律**丢弃**（旧行为是回落 SkillCleanseScope.All =
                // 越界输入拿到最大权限，与 §5.2「不多清无关 buff」的契约相反）。
                // 解析口与按标签 RPC 共用 SkillCleanseScopeWire（同一语义不写第二遍）。
                SkillCleanseScope scope;
                if (!SkillCleanseScopeWire.TryResolve(scopeRaw, out scope))
                {
                    DouluoPlugin.Log.LogWarning("[Coop] RPC_CleanseAllyEx scope 越界，已丢弃：" + scopeRaw);
                    return;
                }
                SkillCleanse.Apply(p, scope, count);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_CleanseAllyEx failed: " + e.Message);
            }
        }

        public static void SendApplyAllyBuff(
            long peerId,
            StatusStat stat,
            float value,
            float duration,
            int maxStacks,
            string displayName,
            string sourceLabel,
            string sourceKey)
        {
            if (peerId == 0L || ZRoutedRpc.instance == null) return;
            try
            {
                var pkg = new ZPackage();
                pkg.Write((int)stat);
                pkg.Write(value);
                pkg.Write(duration);
                pkg.Write(maxStacks);
                pkg.Write(displayName ?? "");
                pkg.Write(sourceLabel ?? "");
                pkg.Write(sourceKey ?? "");
                ZRoutedRpc.instance.InvokeRoutedRPC(peerId, "DdApplyAllyBuff", pkg);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] SendApplyAllyBuff failed: " + e.Message);
            }
        }

        private static void RPC_ApplyAllyBuff(long sender, ZPackage pkg)
        {
            try
            {
                if (pkg == null) return;
                var p = Player.m_localPlayer;
                if (p == null || p.IsDead()) return;
                var soul = SoulState.Local ?? SoulState.Ensure(p);
                if (soul == null) return;

                int statRaw = pkg.ReadInt();
                float value = pkg.ReadSingle();
                float duration = pkg.ReadSingle();
                int maxStacks = pkg.ReadInt();
                string displayName = pkg.ReadString();
                string sourceLabel = pkg.ReadString();
                string sourceKey = pkg.ReadString();

                // F5（2026-12-17）有限性收口：跨端增益 value 非有限（NaN/±Inf）一律 fail-closed 拒收，
                // 不写账本（否则会经 GetStat 求和污染上限/回体乘率，进而把 m_stamina 写成 NaN 并永久粘住）。
                if (!FiniteGuardRules.IsFinite(value))
                {
                    if (!s_allyBuffNonFiniteWarned)
                    {
                        s_allyBuffNonFiniteWarned = true;
                        if (DouluoPlugin.Log != null)
                        {
                            DouluoPlugin.Log.LogWarning("[Coop] RPC_ApplyAllyBuff 拒绝非有限数值（NaN/Inf），已丢弃：statRaw=" + statRaw + " value=" + value);
                        }
                    }
                    return;
                }

                if (!Enum.IsDefined(typeof(StatusStat), statRaw)) return;
                var stat = (StatusStat)statRaw;
                if (stat == StatusStat.ShieldHP)
                {
                    DdBuffs.ApplyShield(soul, p, sourceKey, displayName, value, duration);
                    return;
                }

                soul.Ledger.Apply(new StatusRequest
                {
                    SourceKey = string.IsNullOrEmpty(sourceKey) ? ("skill:ally:" + stat) : sourceKey,
                    DisplayName = displayName,
                    SourceLabel = sourceLabel,
                    Stat = stat,
                    Value = value,
                    MaxStacks = Mathf.Max(1, maxStacks),
                    Duration = Mathf.Max(0.2f, duration),
                    // C 波 · S5 · C5（规格 §5.3-4）：**charge-only stat 用包内已有的 `maxStacks` 派生次数**。
                    // 包体（7 字段）里没有 Charges，而 `HasActiveCharge` 的判据是 `IsChargeBased && Charges > 0`
                    // ⇒ 不派生就是“给队友挂了 hit_immune 却永远不免疫”（不崩、不报错，最难查的一类）。
                    // 不改包布局、不加 RPC；`IsChargeBased` 由账本从 `Charges > 0` 单源推导（Ledger.Apply），禁另写第二个字段。
                    // 对其它 stat 逐位无影响（Charges = 0 = 非次数型，与收端历史行为一致）；旧端没有该 stat 定义，早在上面 return。
                    Charges = SkillChargeRules.IsChargeOnlyStat(stat) ? Mathf.Max(1, maxStacks) : 0
                }, Time.time);

                if (stat == StatusStat.MoveSpeedPct) StatusRuntimeAdapter.SyncMoveSpeed(p, soul);
                else if (stat == StatusStat.AttackSpeedPct) StatusRuntimeAdapter.SyncAnimatorSpeed(p, soul);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_ApplyAllyBuff failed: " + e.Message);
            }
        }

        public static void RouteEnemyTaunt(Character target, Character taunter, float duration)
        {
            if (target == null || taunter == null) return;
            try
            {
                var nv = target.GetComponent<ZNetView>();
                if (nv != null && nv.IsValid() && !nv.IsOwner() && ZRoutedRpc.instance != null)
                {
                    long owner = nv.GetZDO().GetOwner();
                    if (owner != 0L)
                    {
                        ZRoutedRpc.instance.InvokeRoutedRPC(owner, "DdTauntEnemy", target.GetZDOID(), taunter.GetZDOID(), duration);
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RouteEnemyTaunt failed: " + e.Message);
            }
        }

        private static void RPC_TauntEnemy(long sender, ZDOID targetId, ZDOID taunterId, float duration)
        {
            try
            {
                if (ZNetScene.instance == null || targetId.IsNone() || taunterId.IsNone()) return;
                var tGo = ZNetScene.instance.FindInstance(targetId);
                var cGo = ZNetScene.instance.FindInstance(taunterId);
                var target = tGo != null ? tGo.GetComponent<Character>() : null;
                var taunter = cGo != null ? cGo.GetComponent<Character>() : null;
                if (target != null && taunter != null)
                {
                    DdEnemyTaunt.Apply(target, taunter, duration);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_TauntEnemy failed: " + e.Message);
            }
        }

        public static void SendPassiveAura(long peerId, string payload)
        {
            if (peerId == 0L || string.IsNullOrEmpty(payload) || ZRoutedRpc.instance == null) return;
            try
            {
                ZRoutedRpc.instance.InvokeRoutedRPC(peerId, "DdPassiveAura", payload);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] SendPassiveAura failed: " + e.Message);
            }
        }

        private static void RPC_PassiveAura(long sender, string payload)
        {
            try
            {
                PassiveRuntime.ApplyRemoteAuraPacket(sender, payload);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_PassiveAura failed: " + e.Message);
            }
        }

        public static void SendRegisterDamageShare(
            long peerId,
            long casterPeerId,
            string casterName,
            float shareRatio,
            float radiusMeters,
            float durationSeconds,
            string displayName)
        {
            if (peerId == 0L || ZRoutedRpc.instance == null) return;
            try
            {
                var pkg = new ZPackage();
                pkg.Write(casterPeerId);
                pkg.Write(casterName ?? "");
                pkg.Write(shareRatio);
                pkg.Write(radiusMeters);
                pkg.Write(durationSeconds);
                pkg.Write(displayName ?? "");
                ZRoutedRpc.instance.InvokeRoutedRPC(peerId, "DdRegisterDamageShare", pkg);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] SendRegisterDamageShare failed: " + e.Message);
            }
        }

        private static void RPC_RegisterDamageShare(long sender, ZPackage pkg)
        {
            try
            {
                if (pkg == null) return;
                long casterPeerId = pkg.ReadLong();
                string casterName = pkg.ReadString();
                float shareRatio = pkg.ReadSingle();
                float radiusMeters = pkg.ReadSingle();
                float durationSeconds = pkg.ReadSingle();
                string displayName = pkg.ReadString();
                if (casterPeerId == 0L) casterPeerId = sender;
                AllyDamageShareRuntime.ReceiveLinkRegistration(
                    casterPeerId, casterName, shareRatio, radiusMeters, durationSeconds, displayName);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_RegisterDamageShare failed: " + e.Message);
            }
        }

        public static void SendShareDamage(
            long protectorPeerId,
            float sharedDamage,
            int shareDepth,
            string victimName,
            float radiusMeters)
        {
            if (protectorPeerId == 0L || ZRoutedRpc.instance == null) return;
            try
            {
                var pkg = new ZPackage();
                pkg.Write(sharedDamage);
                pkg.Write(shareDepth);
                pkg.Write(victimName ?? "");
                pkg.Write(radiusMeters);
                ZRoutedRpc.instance.InvokeRoutedRPC(protectorPeerId, "DdShareDamage", pkg);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] SendShareDamage failed: " + e.Message);
            }
        }

        private static void RPC_ShareDamage(long sender, ZPackage pkg)
        {
            try
            {
                if (pkg == null) return;
                float sharedDamage = pkg.ReadSingle();
                int shareDepth = pkg.ReadInt();
                string victimName = pkg.ReadString();
                float radiusMeters = pkg.ReadSingle();
                AllyDamageShareRuntime.ReceiveSharedDamage(sender, sharedDamage, shareDepth, victimName, radiusMeters);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_ShareDamage failed: " + e.Message);
            }
        }

        /// <summary>
        /// 客机→owner 的催熟请求（B 波 · B5 起带<b>档位</b>）。
        /// <para>mode 缺省 Ripen：旧调用点/旧行为留空即逐位不变；丰收领域路径显式传 Mature。</para>
        /// </summary>
        public static void SendFertilizePlant(long ownerPeerId, ZDOID plantId, float accel,
            CropAdvance mode = CropAdvance.Ripen)
        {
            if (ownerPeerId == 0L || plantId.IsNone() || ZRoutedRpc.instance == null) return;
            try
            {
                ZRoutedRpc.instance.InvokeRoutedRPC(ownerPeerId, "DdFertilizePlant", plantId, accel,
                    CropMaturityRules.ToWire(mode));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] SendFertilizePlant failed: " + e.Message);
            }
        }

        private static void RPC_FertilizePlant(long sender, ZDOID plantId, float accel, int mode)
        {
            try
            {
                if (ZNetScene.instance == null || plantId.IsNone()) return;
                GameObject go = ZNetScene.instance.FindInstance(plantId);
                Plant plant = go != null ? go.GetComponent<Plant>() : null;
                if (plant == null) return;

                int lvl = 1;
                int rings = 0;
                var players = Player.GetAllPlayers();
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p == null || PeerIdOf(p) != sender) continue;
                    var pnv = p.GetComponent<ZNetView>();
                    ZDO pzdo = (pnv != null && pnv.IsValid()) ? pnv.GetZDO() : null;
                    if (pzdo != null)
                    {
                        lvl = pzdo.GetInt(WorldHookRuntime.ZdoPlayerLevelKey, 1);
                        rings = pzdo.GetInt(WorldHookRuntime.ZdoPlayerRingsKey, 0);
                    }
                    break;
                }
                bool ignored;
                // B 波 · B5：owner 侧也按同一档位结算（客机施放丰收领域 = owner 端一次全熟）。
                WorldHookRuntime.ApplyPlantAccelerationOnOwner(plant, accel, lvl, rings, out ignored,
                    CropMaturityRules.ParseWire(mode));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_FertilizePlant failed: " + e.Message);
            }
        }

        public static void SendBlessPickable(long ownerPeerId, ZDOID pickableId, int bonus)
        {
            if (ownerPeerId == 0L || pickableId.IsNone() || bonus <= 0 || ZRoutedRpc.instance == null) return;
            try
            {
                ZRoutedRpc.instance.InvokeRoutedRPC(ownerPeerId, "DdBlessPickable", pickableId, bonus);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] SendBlessPickable failed: " + e.Message);
            }
        }

        private static void RPC_BlessPickable(long sender, ZDOID pickableId, int bonus)
        {
            try
            {
                if (ZNetScene.instance == null || pickableId.IsNone() || bonus <= 0) return;
                GameObject go = ZNetScene.instance.FindInstance(pickableId);
                Pickable pick = go != null ? go.GetComponent<Pickable>() : null;
                if (pick == null || pick.GetPicked() || !WorldHookRuntime.IsBotanicalPickable(pick)) return;
                WorldHookRuntime.ApplyPickableBonusOnOwner(pick, bonus);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_BlessPickable failed: " + e.Message);
            }
        }

        /// <summary>
        /// 广播本地玩家魂技释放（M7-05 切片四）：Everybody 广播，payload = 施放者 ZDOID + 技能 Order/Slot（环序接收端自算，最小载荷）。
        /// 仅本地玩家施放且联机（有 peer 连接）时发包；单机零包。非 ZDO 键、事件驱动、零常驻成本。
        ///
        /// 13b2（工单 13 范围 4）：在旧广播之后**额外**发一个新名字的演出载荷包
        /// （<see cref="RpcSkillCastVisualEx"/>，带 skill_id + 真身态），让远端能本地查定义库拿到
        /// 自定义技的演出参数。为何新名字而不是给旧 RPC 加尾字段：旧端注册的是三参强类型包，
        /// 字节布局一旦对不上就是 EndOfStreamException（13b1 §5.2 已记录）；新名字在旧端只是静默丢弃，
        /// 旧端仍能收到旧包 → 魂环浮起照旧（只是不演自定义效果）——**旧端体验零退化**。
        /// 没有 skill_id（未开魂 / 旧存档 / 未学到）时不发新包：旧行为逐位不变。
        /// </summary>
        public static void SendSkillCastVisual(Player player, int order, int slot)
        {
            if (player == null || player != Player.m_localPlayer) return; // 仅本地玩家施放才广播
            if (ZRoutedRpc.instance == null || ZNet.instance == null) return;
            if (ZNet.instance.GetPeerConnections() <= 0) return; // 单机不发包
            try
            {
                ZDOID casterId = player.GetZDOID();
                if (casterId.IsNone()) return;
                ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, "DdSkillCastVisual", casterId, order, slot);
                SendSkillCastVisualEx(player, order, slot);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] SendSkillCastVisual failed: " + e.Message);
            }
        }

        /// <summary>
        /// C2（需求 truebody-v1 §C2）：真身期槽 1-6 的施法演出广播。
        /// <para>
        /// 为何**不能**复用 <see cref="SendSkillCastVisual"/>：真身槽位不在 soul.LearnedSkills 里，
        /// <see cref="ResolveCastSkillId"/> 会按 (order=0, slot) 去查已学主动技——轻则落空（Ex 包不发、旧包报个错槽位），
        /// 重则**恰好撞上某条已学主动技**：远端 RPC_SkillCastVisual 会按那条技的环序浮环，Ex 端还会播别人的 VFX（recon 已确认）。
        /// 所以这里只发最小载荷（casterZDOID + order = Core 负哨兵 + slot），**绝不**发 Ex 包。
        /// 注（R2-1 更正）：本方法早期注释声称「order 恒为 0」——该说法已作废（0 在存档解码层就被钳死
        ///（<c>SoulSaveCodec.cs:441-454</c> 只接受正 Order），真正的异常域是 G44 替身负键 -1001..-1009。
        /// 详见 <see cref="TrueBodyCastVisualRules.SentinelOrder"/> 的域分析。
        /// </para>
        /// <para>
        /// 载荷与 RPC 名完全复用既有 DdSkillCastVisual（注册在 <c>Register&lt;ZDOID,int,int&gt;</c>）：
        /// 零新 ZDO 键、零新 RPC 注册、零新 payload 字段。旧端收到本包只会让魂环浮起一次（旧行为，零退化）。
        /// 远端消费端在形态位 MorphMode &gt;= 2 时走真身分支，按 slot 反解 trigger。
        /// </para>
        /// </summary>
        public static void SendTrueBodyCastVisual(Player caster, int slot)
        {
            if (caster == null) return;
            // 守卫口径全部在 Core（纯布尔、可离线单测）；宿主只负责把 ZNet 事实喂进去
            if (!TrueBodyCastVisualRules.ShouldSend(
                    slot,
                    caster == Player.m_localPlayer,
                    ZNet.instance != null && ZNet.instance.GetPeerConnections() > 0,
                    caster.GetZDOID() != ZDOID.None))
            {
                return;
            }
            if (ZRoutedRpc.instance == null) return;
            try
            {
                // R1-2 / R2-1：order 用**负哨兵**而不是 0。普通施法的 order 在存档解码层已钳到 ≥ 1
                //（SoulSaveCodec.cs:441-454），但 G44 槽位重绑的替身身份会经 SkillSystem.cs:2248-2253
                // 把 -1001..-1009 当作 order 发出（今天就在发）⇒ 判别只能“精确等于哨兵”，
                // 不能用 order<=0 这类带值域的判断。哨兵值与判据单源在 Core（禁在此写裸数字）。
                ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, "DdSkillCastVisual", caster.GetZDOID(),
                    TrueBodyCastVisualRules.SentinelOrder, slot);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] SendTrueBodyCastVisual failed: " + e.Message);
            }
        }

        /// <summary>
        /// 缺陷 2（联机视觉）：真身攻击模板（P2）本次实际播放的动画名广播。
        /// 与 <see cref="SendTrueBodyCastVisual"/> 同口径：只在本地玩家施放、联机有 peer、ZDOID 有效时发；
        /// 守卫口径全部在 Core（<see cref="TrueFormAttackAnimRules.ShouldSend"/>）；宿主只喂 ZNet 事实。
        /// 调用点是 TrueBodyInput.CastTemplateAttack，恰在 TryExecute 返回 true（本次招真排上了）之后。
        /// </summary>
        public static void SendTrueFormAttackAnim(Player caster, string anim)
        {
            if (caster == null) return;
            if (!TrueFormAttackAnimRules.ShouldSend(
                    anim,
                    caster == Player.m_localPlayer,
                    ZNet.instance != null && ZNet.instance.GetPeerConnections() > 0,
                    caster.GetZDOID() != ZDOID.None))
            {
                return;
            }
            if (ZRoutedRpc.instance == null) return;
            try
            {
                ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, RpcTrueFormAttackAnim, caster.GetZDOID(), anim);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] SendTrueFormAttackAnim failed: " + e.Message);
            }
        }

        /// <summary>
        /// 13b2：演出载荷包（独立 try，不让它拖死旧广播）。skill_id 解析不到就静默不发。
        /// 13c 口径修正二：trueBody 标志改走 <see cref="SkillTrueBodyState.IsActive"/>（真身【态】口径，
        /// 器/辅助武魂同样成立）；<c>TrueBodyInput.IsActive</c> 是第 0 层输入接管口径（= 真身窗口 ∧ 有怪物技映射，
        /// 器/辅助恒 false，src/TrueBodyInput.cs:36-42），若继续用于远端变体标志，器/辅助真身期会「本地播变体、
        /// 远端播原版」观感分裂（g44-g41-layer-schema.md §1.4 双口径表 / §6 S7）。
        /// </summary>
        private static void SendSkillCastVisualEx(Player player, int order, int slot)
        {
            SoulState soul = s_lastLocalSoul;
            string skillId = ResolveCastSkillId(soul, order, slot);
            if (skillId.Length == 0) return;
            bool trueBody = SkillTrueBodyState.IsActive(soul);
            // A02（联机视觉 Tier 1）：从本次施放上下文取真实落点/朝向/半径/角度/长度/wuhunId/余留圈/领域边界，
            // 走同一 RPC 的扩展段（沿用 ddcastvis1 头 + 追加固定字段，不新增 RPC）。
            // 取不到上下文（如充能重按/无 ctx 分支）⇒ 走旧 5 段载荷（远端回落旧行为，零回归）。
            SkillCastRangePayload range = RemoteCastPayloadBuilder.BuildRangePayload(player, skillId);
            SkillSystem.LastCastContext = null;
            string wire = range != null
                ? SkillCastVisualExCodec.SerializeCast(skillId, trueBody, order, slot, range)
                : SkillCastVisualPayload.Serialize(skillId, trueBody, order, slot);
            var pkg = new ZPackage();
            pkg.Write(wire);
            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, RpcSkillCastVisualEx, pkg);
        }

        /// <summary>
        /// A-2（联机表现 A）：真身怪物技 CSV 路径（<see cref="TrueBodyInput"/> 的 CastMonsterAttack）补发 Ex 包。
        /// 那条路没有 LearnedSkill order/slot 身份，skillId 由调用方（绑定行）给出；复用同一条 DdSkillCastVisualEx RPC 与编解码，
        /// 零新 RPC。调用方先把本次施放上下文写到 <see cref="SkillSystem.LastCastContext"/>（本方法消费后置空）。
        /// <paramref name="trueBodyMonsterCast"/> 显式入参（不靠静态标记时序）：真位置于载荷 flags 的 TrueBodyMonsterCast 位
        /// （鹿王 Eikthyr 演出远端第三段门控）。零新增 catch：守卫全判空早退，风格同 SendRemoteZoneEnd。
        /// </summary>
        public static void SendSkillCastVisualExBySkillId(Player player, string skillId, int slot, SoulState soul, bool trueBodyMonsterCast)
        {
            if (player == null || player != Player.m_localPlayer) return;
            skillId = SkillCastVisualPayload.NormalizeSkillId(skillId);
            if (skillId.Length == 0) return;
            if (ZRoutedRpc.instance == null || ZNet.instance == null) return;
            if (ZNet.instance.GetPeerConnections() <= 0) return;
            if (player.GetZDOID().IsNone()) return;
            bool trueBody = SkillTrueBodyState.IsActive(soul);
            SkillCastRangePayload range = RemoteCastPayloadBuilder.BuildRangePayload(player, skillId);
            SkillSystem.LastCastContext = null;
            if (range != null && trueBodyMonsterCast) range.Flags |= SkillCastRangeFlags.TrueBodyMonsterCast;
            // order：真身怪物技无 LearnedSkill 环序身份，收端 Ex 只把 order/slot 用于日志 ⇒ 用 slot 兜底
            string wire = range != null
                ? SkillCastVisualExCodec.SerializeCast(skillId, trueBody, slot, slot, range)
                : SkillCastVisualPayload.Serialize(skillId, trueBody, slot, slot);
            var pkg = new ZPackage();
            pkg.Write(wire);
            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, RpcSkillCastVisualEx, pkg);
        }

        /// <summary>
        /// A02（联机视觉 Tier 1）：领域提前结束通知（与施放同一条 DdSkillCastVisualEx RPC，kind=AreaEnd + zoneId 配对）。
        /// 唯一调用点 = <see cref="DdPersistentZone"/> 的 OnDestroy（自然到期/开关关闭/手动引爆/魂力耗尽/死亡/销毁
        /// 全都经它），让远端立刻清场，不等 TTL 也不留残留。
        /// 本方法无 try/catch（严守零新增 catch）：守卫全部判空早退，发自本地玩家且联机有 peer 时才会走到发包。
        /// </summary>
        public static void SendRemoteZoneEnd(Player caster, string skillId, int zoneId)
        {
            if (caster == null || caster != Player.m_localPlayer) return;
            if (string.IsNullOrEmpty(skillId) || zoneId == 0) return;
            if (ZRoutedRpc.instance == null || ZNet.instance == null) return;
            if (ZNet.instance.GetPeerConnections() <= 0) return;
            if (caster.GetZDOID().IsNone()) return;
            var pkg = new ZPackage();
            pkg.Write(SkillCastVisualExCodec.SerializeAreaEnd(skillId, zoneId));
            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, RpcSkillCastVisualEx, pkg);
        }

        /// <summary>
        /// 13b2：按（Order, Slot）从本地灵魂状态里找出本次放的是哪个技能定义。
        /// 13c 口径修正一：槽身份解析唯一口——先走 <see cref="SkillSlotRebindRuntime.TryResolve"/>；
        /// 替身窗口内（15s，G44）返回替身 skill_id（远端看到替身技 Ex 演出 + 替身技能名），
        /// 未重绑回落到原 ParseLearned 按（Order, Slot）双匹配（旧行为，兜底）。
        /// 为何走缓存 soul：施放入口在 SkillSystem（本单只读不改签名），那里拿不到 soul；
        /// 缓存由 TickVisualMirror 每帧维护。找不到 ⇒ 空串 ⇒ 远端旧行为。
        /// </summary>
        private static string ResolveCastSkillId(SoulState soul, int order, int slot)
        {
            if (soul == null) return "";
            // 替身身份优先（15s 窗口内）：TryResolve 不解析 LearnedSkills 字符串，无坏存档异常面；
            // 命中返回替身 skill_id（identity.SkillId 由 arm 时 Trim 非空，BuildIdentity 恒非空）
            LearnedSkill identity;
            if (SkillSlotRebindRuntime.TryResolve(soul, slot, out identity) && identity != null)
            {
                string reboundId = SkillCastVisualPayload.NormalizeSkillId(identity.SkillId);
                if (reboundId.Length > 0) return reboundId;
            }
            List<LearnedSkill> learned;
            try { learned = SkillSystem.ParseLearned(soul.LearnedSkills); }
            catch (Exception e)
            {
                // 坏存档的魂技串不能让「施放」整条断掉：解析失败就退回旧演出（skill_id 空）
                DouluoPlugin.Log.LogWarning("[Coop] ResolveCastSkillId parse failed: " + e.Message);
                return "";
            }
            if (learned == null) return "";
            for (int i = 0; i < learned.Count; i++)
            {
                LearnedSkill s = learned[i];
                if (s == null || s.Order != order || s.Slot != slot) continue;
                return SkillCastVisualPayload.NormalizeSkillId(s.SkillId);
            }
            return "";
        }

        // M7-05 切片四：远端魂技释放演出同步接收端。本地玩家收到自己的 Everybody 广播 → 跳过防双播；
        // 远端玩家 → 虚影攻击显现 + 魂环浮起。与切片三「远端开魂亮相不播叫声」区分：魂技触发要播攻击音效（朋友听得到），节流防叠。
        private static void RPC_SkillCastVisual(long sender, ZDOID casterId, int order, int slot)
        {
            try
            {
                if (ZNetScene.instance == null || casterId.IsNone()) return;
                GameObject go = ZNetScene.instance.FindInstance(casterId);
                if (go == null)
                {
                    DouluoPlugin.Log.LogInfo("[Coop] SkillCastVisual: caster instance not found, skip (zdoid=" + casterId + ")");
                    return;
                }
                Player caster = go.GetComponent<Player>();
                if (caster == null || caster.IsDead()) return;
                if (caster == Player.m_localPlayer) return; // 本地玩家广播自收，跳过防双播

                // R1-2 判别位放最前（判据单源在 Core，禁在此写裸比较）：
                // 为何不用 order==0 —— 0 在存档解码层已不可达（SoulSaveCodec.cs:441-454 只接受正 Order），
                // 而 G44 槽重绑的替身身份会发 -1001..-1009（SkillSystem.cs:2248-2253）⇒ 任何带值域的判别
                //（order<=0 / order==0）都会错认；真身直发包用 Core 的精确哨兵（旧端对它零退化）。
                bool isTrueBodyCast = TrueBodyCastVisualRules.IsTrueBodyCastPacket(order);

                PlayerVisualState state = ReadVisualZdo(caster, null);
                SpiritRingFloat.OnRemoteSkillCast(caster, order, slot, state != null ? state.RingYears : null);

                // C2（需求 truebody-v1 §C2）：真身期槽 1-6 的施法动作。
                // 真身槽位不在 soul.LearnedSkills 里，远端只能靠「caster 的形态位 + slot」反解：
                // MorphMode >= 2（武魂真身）是本分支的**子判别**：形态位落后窗 = 4Hz 写节流（≤ 0.25s）
                // + ZDO 网络同步 + 对端 0.25s 读拍。它只筛“该不该演”，不再当“这包是哪一类”的主判别（R1-2）。
                if (isTrueBodyCast && state != null && state.MorphMode >= 2)
                {
                    string[] triggers = TrueBodyCastVisualRules.TriggersForSlot(state.SoulId, slot);
                    bool played = false;
                    for (int i = 0; i < triggers.Length; i++)
                    {
                        // 按序试到命中即停（与本地 TrueFormCastRuntime.Play 同一语义：候选序即优先级）。
                        // 为何**不走** TrueFormCastRuntime.Play：那是本地单施法者的锁窗状态机（记 s_caster 引用、
                        // 起本机动作锁），远端克隆体不该占本机的施法锁窗。
                        // R1-1：走 TriggerForRemoteCast —— 打显式 trigger 与开本克隆体的轮换抑制窗
                        // 绑成一次调用（否则远端克隆体同帧吃轮换 + 显式两个 SetTrigger，观感抽搐）。
                        if (DdTrueFormAnimDriver.TriggerForRemoteCast(caster, triggers[i])) { played = true; break; }
                    }
                    if (!played)
                    {
                        // 合法静默路径（未映射/缺口/未登记/候选全打不中），不是错误：只进 Debug，不报 Warning。
                        string why = TrueBodyCastVisualRules.ExplainMissing(state.SoulId, slot);
                        DouluoPlugin.Log.LogDebug("[Coop] 真身施法动作静默跳过: soul=" + state.SoulId
                            + " slot=" + slot + " reason=" + (why.Length > 0 ? why : "notrigger"));
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_SkillCastVisual failed: " + e.Message);
            }
        }

        // 缺陷 2（联机视觉）：真身攻击模板的远端施法动作接收端。守卫口径与 RPC_SkillCastVisual 同口径且按序。
        // 走 DdTrueFormAnimDriver.TriggerForRemoteCast（打显式 trigger + 开轮换抑制窗成对入口，禁自己拼两句话）。
        private static void RPC_TrueFormAttackAnim(long sender, ZDOID casterId, string anim)
        {
            try
            {
                if (ZNetScene.instance == null || casterId.IsNone()) return;
                GameObject go = ZNetScene.instance.FindInstance(casterId);
                if (go == null)
                {
                    DouluoPlugin.Log.LogInfo("[Coop] TrueFormAttackAnim: caster instance not found, skip (zdoid=" + casterId + ")");
                    return;
                }
                Player caster = go.GetComponent<Player>();
                if (caster == null || caster.IsDead()) return;
                if (caster == Player.m_localPlayer) return; // 本地玩家广播自收，跳过防双播
                // 接收端再校验一次动画名（网线上来的字符串不可信；判据单源在 Core）
                if (!TrueFormAttackAnimRules.IsValidAnimName(anim))
                {
                    DouluoPlugin.Log.LogDebug("[Coop] TrueFormAttackAnim invalid anim name, skip");
                    return;
                }
                if (!DdTrueFormAnimDriver.TriggerForRemoteCast(caster, anim))
                {
                    // 合法静默路径（远端克隆体不在 / 该 Animator 没这个 trigger），不是错误：只进 Debug
                    DouluoPlugin.Log.LogDebug("[Coop] 真身模板招动作静默跳过: anim=" + anim);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_TrueFormAttackAnim failed: " + e.Message);
            }
        }

        /// <summary>
        /// 13b2：远端自定义技演出接收端（<see cref="RpcSkillCastVisualEx"/>）。
        /// 本端只做「本地定义库查表 → 播一个一次性施法演出」，不移不施不放伤害（伤害/命中归 09/13 后续片）。
        /// 未打开定义（基线技 / 客机尚未拉到这条定义 / 定义已被删）⇒ <c>IsFallback</c>，直接返回：
        /// 不抛、不猜、不拿别的技能顶上——旧演出（魂环浮起，已由旧 RPC 完成）照旧。
        /// </summary>
        private static void RPC_SkillCastVisualEx(long sender, ZPackage pkg)
        {
            try
            {
                if (pkg == null || ZNetScene.instance == null) return;

                SkillCastVisualPacket packet;
                string error;
                if (!SkillCastVisualExCodec.TryParse(pkg.ReadString(), out packet, out error))
                {
                    DouluoPlugin.Log.LogWarning("[Coop] RPC_SkillCastVisualEx 包不可用，已丢弃：" + (error ?? ""));
                    return;
                }
                string skillId = packet.SkillId;
                bool trueBody = packet.TrueBody;
                int order = packet.Order;
                int slot = packet.Slot;

                Player caster = FindPlayerByPeer(sender);
                // 本机不重播：本地玩家广播自收直接跳过（施放端与结束通知都跳过；结束通知对本机无条目，本就是空操作）
                bool isLocalCaster = caster != null && caster == Player.m_localPlayer;
                if (isLocalCaster) return;
                if (packet.EventKind == SkillCastVisualEventKind.AreaEnd)
                {
                    // A02：领域提前结束（或自然到期）——按 sender+zoneId 配对清掉远端边界圈
                    RemoteCastAreaRuntime.EndRemoteZone(sender, packet.Range.ZoneId);
                    // 联机表现 C · Wave 3（kind 6 零新包）：环绕飞剑也认同一个结束信号（幂等；未登记 ⇒ 空操作）
                    RemoteCastOrbitRuntime.EndRemoteZone(sender, packet.Range.ZoneId);
                    return;
                }
                // A02 守卫单源：找到施法者 ∧ 不是本机玩家 ∧ 未死亡（纯规则已测本机不重播）
                if (!SkillCastRangeRules.ShouldApplyRemoteCast(caster != null, isLocalCaster, caster != null && caster.IsDead())) return;

                // S4（全面工坊化 · 波 0）：回查必须**含内置**——否则内置技在本机恒算「定义不在库」⇒ `Build` 回落
                // Fallback（朋友只能看到旧演出「只浮环」，且每施一次刷一条「定义不在本机」审计），规格 F46-2。
                // 回查优先级（用户胜 → 内置）由 `SkillDefinitionLookup` 单源裁定，本处不写第二份。
                SkillDefV3 def = SkillDefinitionLookup.Find(skillId);
                // 表现表修复波 S2（规格 presentation-fix-spec.md §5.7 裁决 D7）：把本机按候选链
                // （直查 -> 剥变体后缀）解析出的表现行一并递给远端演出解析，使「def -> 行 -> 默认」两端同序，
                // 否则本地补上行档后会出现「自己看不到、队友看得到」。本快照的音效面仍只看 def（不从行取；
                // 本地表现表音效链自 2026-12-24 器武魂音效修复起改由 SkillSounds.Resolve 按候选键剥后缀查表）。
                SkillPresentationRowV2 presRow = null;
                SoulSkillFx.TryGetPresentation(skillId, out presRow);
                RemoteCastVisualSpec spec = SkillCastVisualRules.Build(def, trueBody, skillId, presRow);
                // A02（联机视觉 Tier 1）：扩展段（真实几何/余留圈/领域边界）随快照传给播放层；
                // 旧 5 段报文 Range 全成分无效 ⇒ 播放层自动回落旧写死参数（零回归）。
                spec.Range = packet.Range;
                spec.SenderPeer = sender;
                if (spec.IsFallback)
                {
                    // 去重：同一条缺失定义只提一句（HUD 式播放路径每次施法都会走到这里，不能刷屏）
                    if (s_auditedMissingVisualDefs.Add(skillId))
                    {
                        DouluoPlugin.Log.LogInfo("[Coop] 远端技「" + skillId + "」（order=" + order + " slot=" + slot
                            + "）的定义不在本机定义库 → 回落旧演出（不播自定义效果）");
                    }
                    return;
                }
                if (!spec.HasAnyCue && (spec.Range == null || !spec.Range.HasAnyAreaVisual)) return;
                PlayRemoteCastVisual(caster, spec);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_SkillCastVisualEx failed: " + e.Message);
            }
        }

        /// <summary>13b2：远端一次施法演出的播放（VFX 预设 + 音效；参数全部来自定义库，不走网）。
        /// A02（联机视觉 Tier 1）：扩展载荷带真实几何/余留圈/领域边界时用它驱动；缺省（旧包）回落旧写死参数。</summary>
        private static void PlayRemoteCastVisual(Player caster, RemoteCastVisualSpec spec)
        {
            Vector3 origin = caster.transform.position;
            Vector3 forward = caster.transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
            forward.Normalize();

            SkillCastRangePayload range = spec != null ? spec.Range : null;
            bool hasGeometry = range != null && range.HasCastGeometry;
            if (hasGeometry)
            {
                // 朝向：施放瞬间水平 forward 的 yaw（与本地 SpawnPresentationVfx 同口径）
                forward = Quaternion.Euler(0f, range.YawDeg, 0f) * Vector3.forward;
            }
            // 旧包回落：四个写死魔数已收口到 Core 常量，只作「无 CastGeometry」缺省
            Vector3 impact = hasGeometry
                ? new Vector3(range.Impact.X, range.Impact.Y, range.Impact.Z)
                : origin + forward * SkillCastRangeRules.LegacyImpactForwardMeters;
            float radius = hasGeometry ? range.Radius : SkillCastRangeRules.LegacyRadius;
            float angle = hasGeometry ? range.Angle : SkillCastRangeRules.LegacyAngle;
            float length = hasGeometry ? range.Length : SkillCastRangeRules.LegacyLength;
            string wid = hasGeometry ? range.WuhunId : "";
            bool directionalLine = hasGeometry && range.DirectionalLine;
            bool hasObstacleHook = hasGeometry && range.HasObstacleHook;
            Color color = range != null && range.VfxRgb >= 0 ? Color32FromRgb(range.VfxRgb) : Color32FromRgb(spec.VfxRgb);
            // A-1：主预设优先吃载荷第 33 段（本机解析后的预设名，含 InferPresetFromPlan / 覆盖层自定义）；
            // 旧包/旧段缺此段 ⇒ 空串回落 spec.VfxPreset（行为不变）。
            string preset = range != null && !string.IsNullOrEmpty(range.VfxPreset) ? range.VfxPreset : spec.VfxPreset;

            // A-1：远端附加原版演出（吐息/鹿王/长老践踏/咆哮）——本地顺序同款，全部放在 SpawnPresetVfx 之前。
            // 门控组合单源 = RemoteCastAttachedFxRules.Plan（内部复用四条既有 Core 谓词）。
            // 施法者 soulId 取 ZDO 视觉镜像 ReadVisualZdo（禁 payload.WuhunId：借行技能里恒为原行武魂）。
            string casterSoulId = caster != null ? (ReadVisualZdo(caster).SoulId ?? "") : "";
            bool trueBodyActive = spec.TrueBodyActive;
            bool monsterCast = range != null && range.TrueBodyMonsterCast;
            RemoteAttachedFxKind attached = RemoteCastAttachedFxRules.Plan(casterSoulId, spec.SkillId, preset,
                trueBodyActive, monsterCast);
            if (RemoteCastAttachedFxRules.Has(attached, RemoteAttachedFxKind.Breath))
                DdDragonBreathFx.Play(caster, forward);
            if (RemoteCastAttachedFxRules.Has(attached, RemoteAttachedFxKind.EikthyrCharge))
                DdEikthyrFx.Play(EikthyrFxKind.ChargeShockwave, impact, forward);
            if (RemoteCastAttachedFxRules.Has(attached, RemoteAttachedFxKind.EikthyrStomp))
                DdEikthyrFx.Play(EikthyrFxKind.Stomp, impact, forward);
            if (RemoteCastAttachedFxRules.Has(attached, RemoteAttachedFxKind.ElderStomp))
                DdElderSkillFx.PlayStomp(caster);
            if (RemoteCastAttachedFxRules.Has(attached, RemoteAttachedFxKind.RoarRow))
                BossRoarRuntime.PlaySkillRow(caster, casterSoulId, spec.SkillId, trueBodyActive);

            // 领域/陷阱（ZoneKind 0/1）已有常驻边界（下方 RemoteCastAreaRuntime.RegisterRemoteZone），
            // 再调 SpawnPresetVfx 会多闪一枚预设法阵（与本地同口径，只跳预设闪）；引导（ZoneKind=2）仍保留。
            bool skipPresetFlash = range != null && range.HasZone && range.ZoneKind != SkillCastRangeRules.ZoneKindChannel;
            if (!string.IsNullOrEmpty(preset) && !skipPresetFlash)
            {
                // S21（远端 cone 门控）：S14 给 SpawnPresetVfx 追加的两个可选参必须补传实参，否则取默认值
                // （targeting=None / presentationKey=""）⇒ 队友端连 5 条豁免龙息/践踏扇形也看不到。
                // · targeting：随 spec 从本机定义库同源（SkillCastVisualRules.Build ← def.Targeting），零载荷改动；
                // · presentationKey：与本地 SpawnPresentationVfx 同一条 Core 解析链（远端本地解析，零载荷改动）。
                string presentationKey = PresentationVfxGateRules.ResolvePresentationKey(spec.SkillId, SkillPresentationRuntime.Rows.ContainsKey);
                SoulSkillFx.SpawnPresetVfx(caster, preset, color, spec.VfxScale,
                    origin, forward, impact, radius, angle, length, wid, directionalLine, hasObstacleHook,
                    spec.Targeting, presentationKey);
            }
            // 立体范围特效（远端队友也播）：在既有 preset 闪之后播同款 2.2m 元素幕/环幕/弧幕 + 拖尾余焰。
            // 仅当载荷带真实施法几何且形状为圆/线/锥（纯规则 RangeVolumeRemoteRules.TryBuildShape，
            // 与本地 InstantRangeVfx 同一套 AimShapeSpec 口径）；元素吃载荷第 34 段 Element（空 ⇒ 中性微光幕）；
            // 颜色用载荷 VfxRgb（同本地元素色来源）。本机施放已由 RPC isLocalCaster 早退 + 本地挂点只服务本机玩家 ⇒ 不重复触发。
            if (range != null && range.HasCastGeometry)
            {
                AimShapeSpec volumeShape;
                if (RangeVolumeRemoteRules.TryBuildShape(range, spec.Targeting, out volumeShape))
                {
                    // 圆心/锥线起点取载荷 Impact（self 圆=施放原点、point 圆=落点、锥/线=施放原点）；
                    // 仅 EnemyFrontSingle 的 Impact 是选中目标位置，此时锥线起点回退施法者当前位置 origin。
                    Vector3 volumeAnchor = volumeShape.Kind == AimShapeKind.Circle || spec.Targeting != SkillTargeting.EnemyFrontSingle
                        ? impact
                        : origin;
                    RangeVolumeVfx.SpawnRemote(volumeAnchor, forward, volumeShape, color, range.Element ?? "");
                }
            }
            if (spec.SoundKind == "prefab") SkillSounds.PlayPrefab(caster, spec.SoundName, spec.Volume, spec.Pitch);
            else if (spec.SoundKind == "file") SkillSounds.PlayFile(caster, spec.SoundName, spec.Volume, spec.Pitch);

            // 旧线框余留（DdRangeLingerVfx.SpawnRemote）已停用（尘拍板去掉）：远端瞬时范围显示由
            // 上方 RangeVolumeVfx.SpawnRemote 立体范围特效 + 既有 preset 闪承担；禁止回加旧余留线框调用。
            // Wave 1 #33：引导 cone/line 形状载体（借用余留形状段）仍走下面远端引导域线框重建（载荷字段保留兼容）。
            // A02：远端领域边界（真实中心/半径/有限时长）。结束/死亡/断线/走远/到期清场在 RemoteCastAreaRuntime 收尾。
            // Wave 1（联机表现 C）：把本机已解析的 preset（#34 天降）与引导锚点/形状（#33 跟人 + cone/line）一并传入。
            if (range != null && SkillCastRangeRules.CanRenderZone(range) && SkillGovernanceConfig.ZoneBoundaryVisible())
            {
                Vector3 zoneCenter = new Vector3(range.ZoneCenter.X, range.ZoneCenter.Y, range.ZoneCenter.Z);
                bool channelShape = RemoteChannelVisualRules.IsChannelShapeCarrier(range);
                bool followCaster = RemoteChannelVisualRules.ShouldFollowCaster(range, spec.Targeting);
                RemoteCastAreaRuntime.RegisterRemoteZone(spec.SenderPeer, range.ZoneId, caster, zoneCenter,
                    range.ZoneRadius, range.ZoneDuration, color, range.ZoneElement, range.OuterRgb, range.ZoneKind,
                    preset, followCaster, channelShape ? range.LingerShape : AimShapeKind.None,
                    channelShape ? range.LingerB : 0f, range.YawDeg);
                // 联机表现 C · Wave 3（kind 6 零新包）：环绕引导技的远端环绕飞剑（受同一个 ZoneBoundaryVisible 门控）。
                // 非环绕/非引导 ⇒ TryRegister 首行自己早退（零开销），不发任何新包。
                RemoteCastOrbitRuntime.TryRegister(spec.SenderPeer, range.ZoneId, caster, spec.SkillId, color,
                    range.ZoneKind, range.ZoneDuration, casterSoulId);
            }
        }

        private static Color Color32FromRgb(int rgb)
        {
            return new Color32((byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF), 255);
        }

        /// <summary>按 RPC 发送者 peer id 找对应的远端玩家（无则 null；新载荷不带 ZDOID，靠 peer 归到人）。
        /// 13c 起公开：<see cref="SkillTeleportRuntime.OnRpcRequest"/> 需要同一「施法者身份」还原。</summary>
        public static Player FindPlayerByPeer(long peerId)
        {
            var players = Player.GetAllPlayers();
            if (players == null) return null;
            for (int i = 0; i < players.Count; i++)
            {
                Player p = players[i];
                if (p == null) continue;
                if (PeerIdOf(p) == peerId) return p;
            }
            return null;
        }

        // ---------- 13b2：位移事后审计（工单 13 范围 4：距离截断 + 落点合法性） ----------

        /// <summary>
        /// 客户端侧：一次 dash 位移执行完后向服务器报告（技能 + 起点 + 终点），请求事后审计。
        ///
        /// 为何是「事后审计」而不是「服务器执行」：Valheim 的玩家位置是 owner 客户端权威
        /// （ZDOMan 里 owner 每帧写自己的 position），服务器没有强制位移的能力；先请求后执行会多一个 RTT
        /// （dash 的即时手感直接变成有延迟）。所以口径 = 客户端本地物理扫掠执行 + 报一笔给服务器，
        /// 服务器用自己的权威定义算上限并判定（超限 → 记日志 + 回拉指令）。
        /// 单机 / 房主自己 / 位移过小（&lt;0.5m，与 dash 执行口的名义下限同口径）→ 零包，旧行为逐位不变。
        /// </summary>
        public static void ReportDashAudit(Player caster, Vector3 from, Vector3 to, string skillId)
        {
            if (caster == null || caster != Player.m_localPlayer) return;
            if (ZRoutedRpc.instance == null || ZNet.instance == null) return;
            if (ZNet.instance.GetPeerConnections() <= 0) return; // 单机零包
            if (ZNet.instance.IsServer()) return;                // 房主自己就是权威，不自审
            float dist = SkillDashAuditRules.HorizontalDistance(to.x - from.x, to.z - from.z);
            if (dist < SkillDashAuditRules.MinimumAuthorizedMeters) return;
            try
            {
                var pkg = new ZPackage();
                pkg.Write(SkillCastVisualPayload.NormalizeSkillId(skillId));
                pkg.Write(from);
                pkg.Write(to);
                // 发服务器：与 SkillRegistrySyncRuntime 同源的 peer id 取法（GetServerPeer().m_uid）
                var serverPeer = ZNet.instance.GetServerPeer();
                long serverPeerId = serverPeer != null ? serverPeer.m_uid : 0L;
                // 拿不到服务器 peer 就不发：ZRoutedRpc.Everybody == 0L，而 InvokeRoutedRPC 对 0L
                // 会走「本地自派发 + 全员广播」，单播包就退化成了广播（与 13a 同款早退对齐）
                if (serverPeerId == 0L) return;
                ZRoutedRpc.instance.InvokeRoutedRPC(serverPeerId, RpcDashAudit, pkg);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] ReportDashAudit failed: " + e.Message);
            }
        }

        // ============================================================================================
        // M8-14：DdDashAudit per-peer 限速（L3' 上行口；滑窗纯函数 SkillRateLimitRules，与 StateBit/传送共用同一套语义）
        // ============================================================================================

        private static readonly Dictionary<long, SkillRateLimitWindow> s_dashAuditWindows =
            new Dictionary<long, SkillRateLimitWindow>();

        private static bool AdmitDashAudit(long sender, float now)
        {
            SkillRateLimitWindow window;
            if (!s_dashAuditWindows.TryGetValue(sender, out window)) window = null;
            var limits = SkillGovernanceConfig.Limits();
            bool admit = SkillRateLimitRules.Admit(ref window, now, limits.DashAuditPerSecond, 1f);
            s_dashAuditWindows[sender] = window;
            return admit;
        }

        /// <summary>
        /// 服务器侧授权距离（片 3 带债⑤）：把定义层的 `destination_mode` 解出来，交给 Core 判据
        /// <see cref="SkillDisplacementRules.ResolveAuditAuthorizedMeters"/>。
        /// 解析失败（参数写坏）⇒ 原样返回旧值（判不了不改旧行为）。
        /// </summary>
        private static float ResolveDashAuditAuthorized(SkillPrimitivePlan plan, float configuredDashDistance)
        {
            if (plan == null || plan.Delivery == null || !plan.Targeting.MapPoint) return configuredDashDistance;
            SkillDisplacementSpec spec;
            string error;
            if (!SkillDisplacementRules.TryResolve(plan.Delivery.RawParams, out spec, out error)) return configuredDashDistance;
            return SkillDisplacementRules.ResolveAuditAuthorizedMeters(
                configuredDashDistance, plan.Targeting.MapPoint, spec.DestinationMode);
        }

        /// <summary>
        /// 服务器侧：用**自己的权威定义**算上限并判定（不信任客户端上报的上限——载荷里根本不带上限）。
        /// 查不到该定义（未编译/已删/非法 id）⇒ 直接放行：判不了就不改变旧行为，也绝不误拉玩家。
        /// </summary>
        private static void RPC_DashAudit(long sender, ZPackage pkg)
        {
            try
            {
                if (pkg == null || ZNet.instance == null || !ZNet.instance.IsServer()) return;
                // M8-14：上行口零限速缺口补齐（L3'）——per-peer 滑窗 5 次/秒，防手改客户端刷审计包打爆房主。
                if (!AdmitDashAudit(sender, Time.time)) return;
                string skillId = pkg.ReadString() ?? "";
                Vector3 from = pkg.ReadVector3();
                Vector3 to = pkg.ReadVector3();
                float reported = SkillDashAuditRules.HorizontalDistance(to.x - from.x, to.z - from.z);

                SkillPrimitivePlan plan;
                float authorized;
                if (string.Equals(skillId, MeteorDescentRules.MechanicAuditSkillId, StringComparison.Ordinal))
                {
                    // m8-s07-meteor 片 4：真身槽 3 陨石天降**没有 CSV 行**（真身怪物技一律不落 CSV）⇒ 服务器查不到定义。
                    // 若按借用的伤害载体（S07_A02 龙威，无 map_point、无 dash_distance）算，回拉阈值只有 1m,
                    // 几百米的正当传送会被判超授权并把玩家拉回起点。授权改走 Core 单源的「地图选点机制」档，
                    // **仍然不看客户端上报的任何数值**（客户端只能声明机制身份，声明不了授权距离）。
                    authorized = SkillDisplacementRules.ResolveAuditAuthorizedMeters(
                        0f, true, SkillDestinationMode.ToMarkedPoint, true);
                }
                else
                {
                    if (skillId.Length == 0 || !SkillPrimitiveRunner.TryGetPlan(skillId, out plan) || plan == null) return;
                    authorized = plan.Delivery != null ? plan.Delivery.DashDistance : 0f;
                    // m8-s07-meteor 片 3（带债⑤）：`DashDistance` 只是 CSV 契约数（S07_A03 旧值 60）——按它算授权会让
                    // >120m（60×RejectMultiplier）的正当传送被判「超授权 2 倍」并被回拉。判据单源在 Core：定义层声明了
                    // `map_point=1` + `to_marked_point` ⇒ 距离本来就不封顶（片 9，尘拍板取消上限）⇒ 授权 = 不限距离。
                    // 为何看定义层而不看客户端上报：客户端才是被审对象，它的任何值都不可信。
                    authorized = ResolveDashAuditAuthorized(plan, authorized);
                }

                SkillDashAuditResult result = SkillDashAuditRules.Evaluate(
                    authorized, reported, Character.InInterior(from), Character.InInterior(to));
                if (result.Verdict == SkillDashAuditVerdict.Allowed) return;

                DouluoPlugin.Log.LogWarning("[Coop] 位移审计 " + result.Verdict + " peer=" + sender
                    + " skill=" + skillId + " 报告 " + reported.ToString("0.##") + "m / 授权 "
                    + result.AuthorizedMeters.ToString("0.##") + "m（上限 "
                    + result.LimitMeters.ToString("0.##") + "m）：" + result.Reason);

                if (result.Verdict != SkillDashAuditVerdict.Rejected) return;
                // 回拉目标 = 起点（不截到「预算边界点」：那个点未经物理扫掠校验，可能是墙里/水里）
                ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcDashRecall, from.x, from.y, from.z);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_DashAudit failed: " + e.Message);
            }
        }

        /// <summary>
        /// 客户端侧：收到服务器回拉指令 → 把本地玩家拉回位移起点（与 dash 同一条安全移动路径）。
        /// 为什么回拉也只能靠这个 RPC：owner 权威下服务器写 ZDO position 会被 owner 下一帧覆盖，
        /// 真正的抗作弊必须等 14 单的服务端治理；本片只把「判定 → 拒绝 → 回拉」链路接通。
        /// </summary>
        private static void RPC_DashRecall(long sender, float x, float y, float z)
        {
            try
            {
                // 13b2-r3（P1 鉴权）：回拉只可能由**服务器**发出——房主 IsServer() 在 RPC_DashAudit 就早退不自审，
                // 所以收包方必然是客机，GetServerPeer() 一定有值；非服务器 peer（含全体广播 0L）一律丢弃。
                // 不加这道校验，任何 peer 都能对任何玩家下发无上限的 transform 传送（比原洞更宽）。
                if (ZNet.instance == null) return;
                ZNetPeer serverPeer = ZNet.instance.GetServerPeer();
                if (serverPeer == null || sender != serverPeer.m_uid) return;
                Player p = Player.m_localPlayer;
                if (p == null || p.IsDead()) return;
                Vector3 target = new Vector3(x, y, z);
                SkillDashSweep.MoveCharacterSafely(p, target);
                // mp-client-restrict-relax（R4）：被回拉不再纯静默，弹一行人话告诉玩家发生了什么。
                DouluoPlugin.ShowMsg(SkillDashAuditRules.RecallNoticeZh);
                DouluoPlugin.Log.LogWarning("[Coop] 位移被服务器判定拒绝，已回拉到起点 " + target);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_DashRecall failed: " + e.Message);
            }
        }

        // M8-13c（G3 他人传送）：RPC 薄壳。协议细节（上行校验 / 扇出路由 / 目标端四门 / 回执人话）
        // 全收口在 SkillTeleportRuntime，本节只做注册回调转发，保证宿主层不直接碰 ZRoutedRpc 签名。
        private static void RPC_TeleportTargetsRequest(long sender, ZPackage package)
        {
            SkillTeleportRuntime.OnRpcRequest(sender, package);
        }

        private static void RPC_TeleportTargetsDeliver(long sender, ZPackage package)
        {
            SkillTeleportRuntime.OnRpcDeliver(sender, package);
        }

        private static void RPC_TeleportTargetsResult(long sender, ZPackage package)
        {
            SkillTeleportRuntime.OnRpcResult(sender, package);
        }

        // M8-13a：定义同步 RPC 壳（双向：请求上行/回包下行），协议细节与分块拼装全在
        // SkillRegistrySyncRuntime（Core 纯逻辑 + 宿主层）；本节只做注册回调转发，保证宿主层不直接碰 ZRoutedRpc 签名。
        private static void RPC_SkillRegistryManifest(long sender, ZPackage package)
        {
            SkillRegistrySyncRuntime.OnRpcManifest(sender, package);
        }

        private static void RPC_SkillRegistryDefinition(long sender, ZPackage package)
        {
            SkillRegistrySyncRuntime.OnRpcDefinition(sender, package);
        }

        // v3.2 第 6 步：投稿 RPC 薄壳（客机上行/服务器回执），协议细节全在 SkillRegistrySyncRuntime；
        // 本节只做注册回调转发，保证宿主层不直接碰 ZRoutedRpc 签名。
        private static void RPC_SkillRegistrySubmit(long sender, ZPackage package)
        {
            SkillRegistrySyncRuntime.OnRpcSubmit(sender, package);
        }

        // A06-b（服主远程管理·阶段2）：管理指令/回执/快照 RPC 薄壳（双向；单 RPC 名 DdAdminRemoteOp）。
        // 门 1/载荷解析/目标端执行/挂起表/审计全收口 AdminRemoteRuntime，本节只做注册回调转发。
        private static void RPC_AdminRemoteOp(long sender, ZPackage package)
        {
            AdminRemoteRuntime.OnRpc(sender, package);
        }

        // B5（world-store spec §4.1）：权威写协议 4 条 RPC 薄壳（注册在 EnsureWorldRpcs 段末）。
        // 协议/准入/重算/挂起表/回滚全收口 WorldMutationRuntime，本节只做回调转发（零新增异常收口子句）。
        private static void RPC_WorldProfileRequest(long sender, ZPackage package)
        {
            WorldMutationRuntime.OnRpcProfileRequest(sender, package);
        }

        private static void RPC_WorldProfileSync(long sender, ZPackage package)
        {
            WorldMutationRuntime.OnRpcProfileSync(sender, package);
        }

        private static void RPC_WorldMutation(long sender, ZPackage package)
        {
            WorldMutationRuntime.OnRpcMutation(sender, package);
        }

        private static void RPC_WorldMutationAck(long sender, ZPackage package)
        {
            WorldMutationRuntime.OnRpcMutationAck(sender, package);
        }

        // M8-13e（G43）：状态位 RPC 薄壳。整包校验/自收守卫/死亡硬判/落表全收口在 SkillStateBitRuntime，
        // 本节只做注册回调转发，保证宿主层不直接碰 ZRoutedRpc 签名。
        private static void RPC_SkillStateBit(long sender, ZPackage package)
        {
            SkillStateBitRuntime.OnRpc(sender, package);
        }

        // 联机表现 C · Wave 2：事件期视觉 RPC 薄壳（新 RPC 名 DdSkillFxEvent，kind 1..4 分派）。
        // 解析 / 自收守卫 / 预算 / 分派全收口 RemoteCastFxRuntime，本节只做注册回调转发（零自带 try/catch）。
        private static void RPC_SkillFxEvent(long sender, ZPackage package)
        {
            RemoteCastFxRuntime.OnRpc(sender, package);
        }

        // 伤害数字分色 · 多人全端同步（保底版乙）：色号包 RPC 薄壳。自收守卫/cfg 门/校验/配对/染色全收口在
        // DamageNumberColorCoopRuntime，本节只做注册回调转发（零自带 try/catch，异常由 runtime 内记日志）。
        private static void RPC_DamageNumberTint(long sender, int tint, int textType, Vector3 pos, string text)
        {
            DamageNumberColorCoopRuntime.OnRpcDamageNumberTint(sender, tint, textType, pos, text);
        }

        private static void WriteVulnZdo(ZDO zdo, float vulnPct, float vulnSec)
        {
            if (zdo == null || vulnPct <= 0f || vulnSec <= 0f) return;
            float now = SoulRing.NetNow();
            float prevPct = zdo.GetFloat("dd_debuff_vuln", 0f);
            float prevUntil = zdo.GetFloat("dd_debuff_vuln_until", 0f);
            float nextUntil;
            float mergedPct = CombatPipeline.MergeDebuffPctAndExpiry(prevPct, prevUntil, vulnPct, vulnSec, now, out nextUntil);
            zdo.Set("dd_debuff_vuln", mergedPct);
            zdo.Set("dd_debuff_vuln_until", nextUntil);
        }

        /// <summary>
        /// **G-4 attack_slow 的 ZDO 键对（键名单源 <see cref="EnemyDebuffSyncRules"/>）唯一写点**（形制照 <see cref="WriteVulnZdo"/>）：
        /// owner 写、任意端读，让非 owner 端的 <c>DdAttackSlow.GetActiveSlowPct</c> / <c>Snapshot</c> 也读得到幅度。
        /// 幅度/到期合并走 Core 单源 <see cref="EnemyDebuffSyncRules.MergePctAndUntil"/>。
        /// </summary>
        private static void WriteAttackSlowZdo(ZDO zdo, float pct, float sec)
        {
            if (zdo == null) return;
            float clampedPct = EnemyDebuffSyncRules.ClampSlowPct(pct);
            if (clampedPct <= 0f || !EnemyDebuffSyncRules.IsFinite(sec) || sec <= 0f) return;
            float nextUntil;
            float mergedPct = EnemyDebuffSyncRules.MergePctAndUntil(
                zdo.GetFloat(EnemyDebuffSyncRules.AttackSlowPctKey, 0f),
                zdo.GetFloat(EnemyDebuffSyncRules.AttackSlowUntilKey, 0f),
                clampedPct, sec, SoulRing.NetNow(), out nextUntil);
            zdo.Set(EnemyDebuffSyncRules.AttackSlowPctKey, mergedPct);
            zdo.Set(EnemyDebuffSyncRules.AttackSlowUntilKey, nextUntil);
        }

        private static void RPC_DebuffEnemy(long sender, ZDOID targetId, float atkSlowPct, float atkSlowSec, float vulnPct, float vulnSec)
        {
            try
            {
                if (ZNetScene.instance == null || targetId.IsNone()) return;
                var go = ZNetScene.instance.FindInstance(targetId);
                if (go == null) return;
                var ch = go.GetComponent<Character>();
                if (ch == null || ch.IsDead()) return;
                if (atkSlowPct > 0f && atkSlowSec > 0f)
                {
                    var comp = ch.gameObject.GetComponent<DdAttackSlow>() ?? ch.gameObject.AddComponent<DdAttackSlow>();
                    comp.Apply(atkSlowPct, atkSlowSec);
                    // G-4（联机同步修复）：owner 端把幅度/到期写进 ZDO 对（与 vuln 分支同款取 zdo/门）。
                    var azdo = ch.GetZDOID().IsNone() ? null : ch.GetComponent<ZNetView>()?.GetZDO();
                    if (azdo != null && ch.IsOwner())
                    {
                        WriteAttackSlowZdo(azdo, atkSlowPct, atkSlowSec);
                    }
                }
                if (vulnPct > 0f && vulnSec > 0f)
                {
                    var vcomp = ch.gameObject.GetComponent<DdVulnerable>() ?? ch.gameObject.AddComponent<DdVulnerable>();
                    vcomp.Apply(vulnPct, vulnSec);
                    var zdo = ch.GetZDOID().IsNone() ? null : ch.GetComponent<ZNetView>()?.GetZDO();
                    if (zdo != null && ch.IsOwner())
                    {
                        WriteVulnZdo(zdo, vulnPct, vulnSec);
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_DebuffEnemy failed: " + e.Message);
            }
        }

        public static void RouteEnemyDebuff(Character c, float atkSlowPct, float atkSlowSec, float vulnPct, float vulnSec)
        {
            if (c == null) return;
            try
            {
                var nv = c.GetComponent<ZNetView>();
                if (nv != null && nv.IsValid() && !nv.IsOwner() && ZRoutedRpc.instance != null)
                {
                    long owner = nv.GetZDO().GetOwner();
                    if (owner != 0L)
                    {
                        ZRoutedRpc.instance.InvokeRoutedRPC(owner, "DdDebuffEnemy", c.GetZDOID(), atkSlowPct, atkSlowSec, vulnPct, vulnSec);
                    }
                }
                else if (nv != null && nv.IsValid() && nv.IsOwner())
                {
                    // G-4：owner 分支同时写 vuln（既有）与 attack_slow（新增）两组 ZDO 键（逐项各 1 次写点）。
                    if (vulnPct > 0f) WriteVulnZdo(nv.GetZDO(), vulnPct, vulnSec);
                    if (atkSlowPct > 0f) WriteAttackSlowZdo(nv.GetZDO(), atkSlowPct, atkSlowSec);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RouteEnemyDebuff failed: " + e.Message);
            }
        }

        /// <summary>
        /// **ZDO 键 `dd_debuff_break` / `dd_debuff_break_until` 唯一写点**（形制照 <see cref="WriteVulnZdo"/>）：
        /// 无甲世界（默认世界）破甲转易伤的消费点在**攻击方**伤害前缀，故必须让任意端读得到，
        /// 与易伤同款先例（owner 写、任意端读；随怪物 ZDO 存档）。幅度合并取强单源 `ArmorBreakRules.MergePct`。
        /// </summary>
        private static void WriteArmorBreakZdo(ZDO zdo, float pct, float sec)
        {
            if (zdo == null || pct <= 0f || sec <= 0f) return;
            float now = SoulRing.NetNow();
            float prevPct = zdo.GetFloat("dd_debuff_break", 0f);
            float prevUntil = zdo.GetFloat("dd_debuff_break_until", 0f);
            float nextUntil;
            float mergedPct = ArmorBreakRules.MergePct(prevPct, prevUntil, pct, sec, now, out nextUntil);
            zdo.Set("dd_debuff_break", mergedPct);
            zdo.Set("dd_debuff_break_until", nextUntil);
        }

        // M2（P0-4）：破甲跨端处理器——形制照 RPC_DebuffEnemy（查找 → 校验 → IsDead 早退 → 写组件 → owner 写 ZDO 对）。
        private static void RPC_ArmorBreakEnemy(long sender, ZDOID targetId, float pct, float sec)
        {
            try
            {
                if (ZNetScene.instance == null || targetId.IsNone()) return;
                var go = ZNetScene.instance.FindInstance(targetId);
                if (go == null) return;
                var ch = go.GetComponent<Character>();
                if (ch == null || ch.IsDead()) return;
                if (pct <= 0f || sec <= 0f) return;
                float clamped = ArmorBreakRules.ClampPct(pct);
                if (clamped <= 0f) return;
                var comp = ch.gameObject.GetComponent<DdArmorBreak>();
                if (comp == null) comp = ch.gameObject.AddComponent<DdArmorBreak>();
                comp.Apply(clamped, sec);
                var zdo = ch.GetZDOID().IsNone() ? null : ch.GetComponent<ZNetView>()?.GetZDO();
                if (zdo != null && ch.IsOwner())
                {
                    WriteArmorBreakZdo(zdo, clamped, sec);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_ArmorBreakEnemy failed: " + e.Message);
            }
        }

        // M2（P0-4）：破甲施加路由——与 RouteEnemyDebuff 同形（非 owner ⇒ 一条路由 RPC 交 owner 结算；
        // 本机即 owner ⇒ 直接写 ZDO 对）。零 RPC 的单机/host 路径与旧口径一致。
        public static void RouteEnemyArmorBreak(Character c, float pct, float sec)
        {
            if (c == null) return;
            try
            {
                var nv = c.GetComponent<ZNetView>();
                if (nv != null && nv.IsValid() && !nv.IsOwner() && ZRoutedRpc.instance != null)
                {
                    long owner = nv.GetZDO().GetOwner();
                    if (owner != 0L)
                    {
                        ZRoutedRpc.instance.InvokeRoutedRPC(owner, "DdArmorBreakEnemy", c.GetZDOID(), pct, sec);
                    }
                }
                else if (nv != null && nv.IsValid() && nv.IsOwner() && pct > 0f)
                {
                    WriteArmorBreakZdo(nv.GetZDO(), pct, sec);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RouteEnemyArmorBreak failed: " + e.Message);
            }
        }

        // 批 3 · P1-4（束缚/定身）：施加路由——与 RouteEnemyArmorBreak 同形。
        // 联机口径（写死）：非 owner 不直接改移动（改了无效），只发一条路由 RPC 交 owner 结算；
        // owner 直接写 ZDO 对（单机 = owner = local ⇒ 零 RPC，与 ApplyArmorBreak 逐字节同形）。
        public static void RouteEnemyRoot(Character c, float pct, float sec)
        {
            if (c == null) return;
            try
            {
                var nv = c.GetComponent<ZNetView>();
                if (nv != null && nv.IsValid() && !nv.IsOwner() && ZRoutedRpc.instance != null)
                {
                    long owner = nv.GetZDO().GetOwner();
                    if (owner != 0L)
                    {
                        ZRoutedRpc.instance.InvokeRoutedRPC(owner, "DdRootEnemy", c.GetZDOID(), pct, sec);
                    }
                }
                else if (nv != null && nv.IsValid() && nv.IsOwner() && pct > 0f)
                {
                    WriteRootZdo(nv.GetZDO(), pct, sec);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RouteEnemyRoot failed: " + e.Message);
            }
        }

        /// <summary>
        /// **ZDO 键 `dd_debuff_root` / `dd_debuff_root_until` 唯一写点**（形制照 <see cref="WriteArmorBreakZdo"/>）：
        /// 幅度合并取强（100 满值永远压过旧值）+ 到期取晚，单源 = <see cref="SkillRootRules.MergePct"/>。
        /// 其它端读 ZDO 判「是否被定身」（HUD/免疫），唯一读点 = DdEnemyDebuffs.RootOf。
        /// </summary>
        private static void WriteRootZdo(ZDO zdo, float pct, float sec)
        {
            if (zdo == null || pct <= 0f || sec <= 0f) return;
            float now = SoulRing.NetNow();
            float prevPct = zdo.GetFloat("dd_debuff_root", 0f);
            float prevUntil = zdo.GetFloat("dd_debuff_root_until", 0f);
            float nextUntil;
            float mergedPct = SkillRootRules.MergePct(prevPct, prevUntil, pct, sec, now, out nextUntil);
            zdo.Set("dd_debuff_root", mergedPct);
            zdo.Set("dd_debuff_root_until", nextUntil);
        }

        // 批 3 · P1-4：束缚/定身跨端处理器——形制照 RPC_ArmorBreakEnemy（查找 → 校验 → IsDead 早退 → 加组件 → owner 写 ZDO 对）。
        private static void RPC_RootEnemy(long sender, ZDOID targetId, float pct, float sec)
        {
            try
            {
                if (ZNetScene.instance == null || targetId.IsNone()) return;
                var go = ZNetScene.instance.FindInstance(targetId);
                if (go == null) return;
                var ch = go.GetComponent<Character>();
                if (ch == null || ch.IsDead()) return;
                if (pct <= 0f || sec <= 0f) return;
                float clamped = SkillRootRules.ClampPct(pct);
                if (clamped <= 0f) return;
                var comp = ch.gameObject.GetComponent<DdEnemyRoot>();
                if (comp == null) comp = ch.gameObject.AddComponent<DdEnemyRoot>();
                comp.Apply(sec);
                var zdo = ch.GetZDOID().IsNone() ? null : ch.GetComponent<ZNetView>()?.GetZDO();
                if (zdo != null && ch.IsOwner())
                {
                    WriteRootZdo(zdo, clamped, sec);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_RootEnemy failed: " + e.Message);
            }
        }

        // ============================================================================================
        // 联机同步修复批（G-5 slow / G-1 stun / G-1 stagger_flat）：3 条新 RPC + 3 组 ZDO 键
        // （键名与合并纯函数单源 = Core EnemyDebuffSyncRules；本文件禁裸字面量新键名）。
        // ============================================================================================

        /// <summary>
        /// **G-5 slow 的 ZDO 键对（<see cref="EnemyDebuffSyncRules.SlowPctKey"/> / <see cref="EnemyDebuffSyncRules.SlowUntilKey"/>）唯一写点**
        /// （形制照 <see cref="WriteVulnZdo"/>）：幅度/到期合并走 Core 单源 <see cref="EnemyDebuffSyncRules.MergePctAndUntil"/>。
        /// </summary>
        private static void WriteSlowZdo(ZDO zdo, float pct, float sec)
        {
            if (zdo == null) return;
            float clampedPct = EnemyDebuffSyncRules.ClampSlowPct(pct);
            if (clampedPct <= 0f || !EnemyDebuffSyncRules.IsFinite(sec) || sec <= 0f) return;
            float nextUntil;
            float mergedPct = EnemyDebuffSyncRules.MergePctAndUntil(
                zdo.GetFloat(EnemyDebuffSyncRules.SlowPctKey, 0f),
                zdo.GetFloat(EnemyDebuffSyncRules.SlowUntilKey, 0f),
                clampedPct, sec, SoulRing.NetNow(), out nextUntil);
            zdo.Set(EnemyDebuffSyncRules.SlowPctKey, mergedPct);
            zdo.Set(EnemyDebuffSyncRules.SlowUntilKey, nextUntil);
        }

        /// <summary>
        /// G-5 slow 路由（**唯一发送点**，与 <see cref="RouteEnemyRoot"/> 同形，多一个返回值）：
        /// 非 owner ⇒ 一条 RPC 交 owner 端挂 SE + 写 ZDO；owner ⇒ 直接写 ZDO 对。
        /// 返回 true = 已发出 RPC 或已写 ZDO；false = 无主 / 离线（无 ZNetView）⇒ 调用方回落本地。
        /// </summary>
        public static bool RouteEnemySlow(Character c, float pct, float sec)
        {
            if (c == null) return false;
            try
            {
                var nv = c.GetComponent<ZNetView>();
                if (nv != null && nv.IsValid() && !nv.IsOwner() && ZRoutedRpc.instance != null)
                {
                    long owner = nv.GetZDO().GetOwner();
                    if (owner != 0L)
                    {
                        ZRoutedRpc.instance.InvokeRoutedRPC(owner, "DdSlowEnemy", c.GetZDOID(), pct, sec);
                        return true;
                    }
                    return false;
                }
                if (nv != null && nv.IsValid() && nv.IsOwner())
                {
                    WriteSlowZdo(nv.GetZDO(), pct, sec);
                    return true;
                }
                return false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RouteEnemySlow failed: " + e.Message);
                return false;
            }
        }

        // G-5：slow 跨端处理器——形制照 RPC_RootEnemy（查找 → 校验 → IsDead 早退 → 本地挂 SE → owner 写 ZDO 对）。
        // 不二次套 DR：发送方已把被动/DR 与 ClampSlow 算完，本处只带最终生效值。
        private static void RPC_SlowEnemy(long sender, ZDOID targetId, float pct, float sec)
        {
            try
            {
                if (ZNetScene.instance == null || targetId.IsNone()) return;
                var go = ZNetScene.instance.FindInstance(targetId);
                if (go == null) return;
                var ch = go.GetComponent<Character>();
                if (ch == null || ch.IsDead()) return;
                float clampedPct = EnemyDebuffSyncRules.ClampSlowPct(pct);
                float dur = SkillControlDurationCaps.ClampSlow(sec);
                if (clampedPct <= 0f || dur <= 0f) return;
                int encodedLevel = CombatPipeline.EncodeSlowLevel(clampedPct);
                if (encodedLevel <= 0) return;
                float appliedPct = CombatPipeline.DecodeSlowPct(encodedLevel);
                float clampedDur = Mathf.Max(0.5f, dur);
                DdEnemyDebuffs.ApplySlowLocal(ch, encodedLevel, clampedDur);
                var zdo = ch.GetZDOID().IsNone() ? null : ch.GetComponent<ZNetView>()?.GetZDO();
                if (zdo != null && ch.IsOwner())
                {
                    WriteSlowZdo(zdo, appliedPct, clampedDur);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_SlowEnemy failed: " + e.Message);
            }
        }

        /// <summary>
        /// **G-1 stun 的 ZDO 单键（<see cref="EnemyDebuffSyncRules.StunUntilKey"/>）唯一写点**：
        /// 眩晕是二元态（无幅度），只写到期时刻（取晚）。
        /// </summary>
        private static void WriteStunZdo(ZDO zdo, float sec)
        {
            if (zdo == null) return;
            float prev = zdo.GetFloat(EnemyDebuffSyncRules.StunUntilKey, 0f);
            float until = EnemyDebuffSyncRules.MergeUntil(prev, sec, SoulRing.NetNow());
            if (until <= 0f) return;
            zdo.Set(EnemyDebuffSyncRules.StunUntilKey, until);
        }

        /// <summary>
        /// G-1 stun 路由（唯一发送点，形制照 <see cref="RouteEnemyRoot"/>）：
        /// 非 owner ⇒ 一条 RPC 交 owner 端挂组件 + 播原版硬直 + 写 ZDO；owner ⇒ 直接写 ZDO。
        /// </summary>
        public static void RouteEnemyStun(Character c, Vector3 dir, float sec)
        {
            if (c == null) return;
            try
            {
                var nv = c.GetComponent<ZNetView>();
                if (nv != null && nv.IsValid() && !nv.IsOwner() && ZRoutedRpc.instance != null)
                {
                    long owner = nv.GetZDO().GetOwner();
                    if (owner != 0L)
                    {
                        ZRoutedRpc.instance.InvokeRoutedRPC(owner, "DdStunEnemy", c.GetZDOID(), dir, sec);
                    }
                }
                else if (nv != null && nv.IsValid() && nv.IsOwner())
                {
                    WriteStunZdo(nv.GetZDO(), sec);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RouteEnemyStun failed: " + e.Message);
            }
        }

        // G-1：stun 跨端处理器——查找 → 校验 → 时长帽 → 调 DdEnemyStun.Apply（owner 端内部会 RouteEnemyStun → WriteStunZdo，
        // 故本处不再另写一份 WriteStunZdo，写点唯一）。
        private static void RPC_StunEnemy(long sender, ZDOID targetId, Vector3 dir, float sec)
        {
            try
            {
                if (ZNetScene.instance == null || targetId.IsNone()) return;
                var go = ZNetScene.instance.FindInstance(targetId);
                if (go == null) return;
                var ch = go.GetComponent<Character>();
                if (ch == null || ch.IsDead()) return;
                if (!EnemyDebuffSyncRules.IsFinite(dir.x) || !EnemyDebuffSyncRules.IsFinite(dir.y) || !EnemyDebuffSyncRules.IsFinite(dir.z)) return;
                float dur = SkillControlDurationCaps.ClampStun(sec);
                if (dur <= 0f) return;
                Vector3 d = dir;
                d.y = 0f;
                if (d.sqrMagnitude < 1e-4f) d = ch.transform.forward;
                DdEnemyStun.Apply(ch, d.normalized, dur);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_StunEnemy failed: " + e.Message);
            }
        }

        /// <summary>
        /// G-1 stagger_flat 路由（方案 S-2：只改技能载荷那一个调用点，冲撞/拉拽削韧仍走本地反射 = 同族缺口已登记）：
        /// 非 owner ⇒ 一条 RPC 交 owner 端反射调 <c>Character.AddStaggerDamage</c> 累积；owner / 离线 ⇒ 本地累积。
        /// </summary>
        public static void RouteEnemyStagger(Character c, float points, Vector3 dir)
        {
            if (c == null) return;
            try
            {
                var nv = c.GetComponent<ZNetView>();
                if (nv != null && nv.IsValid() && !nv.IsOwner() && ZRoutedRpc.instance != null)
                {
                    long owner = nv.GetZDO().GetOwner();
                    if (owner != 0L)
                    {
                        ZRoutedRpc.instance.InvokeRoutedRPC(owner, "DdStaggerEnemy", c.GetZDOID(), points, dir);
                        return;
                    }
                }
                DdStaggerRuntime.AddPoints(c, points, dir);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RouteEnemyStagger failed: " + e.Message);
            }
        }

        // G-1：stagger_flat 跨端处理器——owner 端反射累积（调 InvokeLocal，不再走路由防环）+ 入站钳上限。
        private static void RPC_StaggerEnemy(long sender, ZDOID targetId, float points, Vector3 dir)
        {
            try
            {
                if (ZNetScene.instance == null || targetId.IsNone()) return;
                var go = ZNetScene.instance.FindInstance(targetId);
                if (go == null) return;
                var ch = go.GetComponent<Character>();
                if (ch == null || ch.IsDead()) return;
                if (!EnemyDebuffSyncRules.IsFinite(points) || !EnemyDebuffSyncRules.IsFinite(dir.x)
                    || !EnemyDebuffSyncRules.IsFinite(dir.y) || !EnemyDebuffSyncRules.IsFinite(dir.z)) return;
                float clamped = Mathf.Min(points, SkillParamRules.MaxStaggerFlatPoints);
                if (clamped <= 0f) return;
                DdStaggerRuntime.InvokeLocal(ch, clamped, dir);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_StaggerEnemy failed: " + e.Message);
            }
        }

        // 地面魂环所有权原子仲裁：当前 ZDO Owner 仅把所有权转交给第一位合法请求者（防并发封装刷环）
        private static void RPC_RequestLootOwn(long sender, ZDOID targetId)
        {
            try
            {
                if (ZNetScene.instance == null || targetId.IsNone() || sender == 0L) return;
                var go = ZNetScene.instance.FindInstance(targetId);
                if (go == null) return;
                var drop = go.GetComponent<ItemDrop>();
                if (drop == null || SoulRing.IsGroundDropConsumed(drop)) return;
                var nv = drop.GetComponent<ZNetView>();
                if (nv == null || !nv.IsValid() || !nv.IsOwner()) return;
                var zdo = nv.GetZDO();
                if (zdo == null || zdo.GetBool(SoulRing.ZdoLootConsumed, false)) return;

                var sm = SoulRing.ReadLootState(drop);
                string unusedReason;
                if (sm.OccupiedByPeerId != 0L || !sm.CanInteract(sender, SoulRing.NetNow(), out unusedReason)) return;

                zdo.SetOwner(sender);
                DouluoPlugin.Log.LogInfo("[Coop] Transferred ground ring ownership to peer=" + sender + " zdoid=" + targetId);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_RequestLootOwn failed: " + e.Message);
            }
        }

        public static void BeginPackageGroundRing(Player player, ItemDrop groundDrop)
        {
            if (player == null || groundDrop == null) return;
            var nv = groundDrop.GetComponent<ZNetView>();
            bool isSingleOrHost = ZNet.instance == null
                || ZNet.instance.IsServer()
                || ZNet.instance.GetPeerConnections() == 0;
            if (nv == null || !nv.IsValid() || nv.IsOwner() || isSingleOrHost)
            {
                SoulRing.TryPackageGroundRing(player, groundDrop);
                return;
            }
            var zdo = nv.GetZDO();
            long owner = zdo != null ? zdo.GetOwner() : 0L;
            if (owner == 0L || ZRoutedRpc.instance == null || zdo == null || zdo.m_uid.IsNone())
            {
                if (player == Player.m_localPlayer)
                {
                    DouluoPlugin.ShowMsg("魂环归属同步中，请稍候重试");
                }
                return;
            }
            if (!SoulRing.CanStartRemotePackage(player, groundDrop)) return;

            ZRoutedRpc.instance.InvokeRoutedRPC(owner, "DdRequestLootOwn", zdo.m_uid);
            if (DouluoPlugin.Instance != null)
            {
                var existing = groundDrop.GetComponent<DdPendingPackage>();
                if (existing == null) existing = groundDrop.gameObject.AddComponent<DdPendingPackage>();
                existing.Begin(player, groundDrop);
            }
            else if (player == Player.m_localPlayer)
            {
                DouluoPlugin.ShowMsg("归属校验未就绪，请重试");
            }
        }

        public static long PeerIdOf(Player p)
        {
            if (p == null) return 0L;
            long zdoidUid = p.GetZDOID().UserID;
            var nv = p.GetComponent<ZNetView>();
            long ownerUid = (nv != null && nv.IsValid() && nv.GetZDO() != null) ? nv.GetZDO().GetOwner() : 0L;
            long fallbackUid = ZNet.GetUID();
            return CoopRules.ResolveTargetPeerId(zdoidUid, ownerUid, fallbackUid);
        }

        public static string NetworkStatusLine()
        {
            string role = "单机";
            if (ZNet.instance != null && ZNet.instance.GetPeerConnections() > 0)
            {
                role = ZNet.instance.IsServer() ? "P2P房主" : "P2P客机";
            }
            else if (ZNet.instance != null && !ZNet.instance.IsServer())
            {
                role = "P2P客机";
            }
            bool isAdmin = SynchronizationManager.Instance != null && SynchronizationManager.Instance.PlayerIsAdmin;
            return string.Format("联机={0} 规则锁Admin={1} 指纹={2} RPC={3} 握手={4}",
                role, isAdmin, LocalFingerprintShort, s_worldRpcsRegistered, s_lastHandshakeResult);
        }

        // ---------- 玩家 ZDO 视觉镜像与身周浮动魂环 ----------
        public static void TickVisualMirror(Player localPlayer, SoulState localSoul)
        {
            // 13b2：魂技演出载荷要用 soul 查「本槽位放的是哪个 skill_id」，而施放入口在 SkillSystem（本单只读），
            // 所以在此把最近一次的 soul 引用留个只读快照（赋值必须在节流 return 之前，否则开魂等低频事件会漏采）。
            if (localSoul != null) s_lastLocalSoul = localSoul;

            // C5（需求 truebody-v1 §C5）：远端玩家真身期换/拔/收武器不露浮空武器。
            // 钩子在 4Hz 镜像拍子**之前**：镜像签名（soulId:morphMode:scale:tint）不含武器，
            // SyncRemoteVisual 只在签名变化时重建，而队友的 VisEquipment 直读 ZDO 新建的 Renderer 根本不会触发重建；
            // 挂在 4Hz 上还会留 0.25s 的浮空窗口 ⇒ 这里独立 10Hz，与本地 A2（SkillSystem.TickTrueBody）同一 Core 常量。
            // 成本：账本里没有该 pid 的键时 RefreshHiddenVisuals 是 O(1) 字典早退（见 BeastMorph.cs 首三行），
            // 非真身远端玩家几乎零开销；只有真身期远端玩家才会真扫 Visual 子树。
            if (TrueBodyVisualLedgerRules.ShouldScan(Time.time, s_remoteLedgerScanAt, TrueBodyVisualLedgerRules.ScanIntervalSeconds))
            {
                s_remoteLedgerScanAt = Time.time;
                RefreshRemoteHiddenVisuals(localPlayer);
            }

            if (Time.time < s_nextVisualSyncAt) return;
            s_nextVisualSyncAt = Time.time + 0.25f;

            try
            {
                if (localPlayer != null && localSoul != null)
                {
                    WriteLocalVisualZdo(localPlayer, localSoul);
                }

                var players = Player.GetAllPlayers();
                var activeIds = new HashSet<int>();
                for (int i = 0; i < players.Count; i++)
                {
                    var p = players[i];
                    if (p == null) continue;
                    int pid = p.GetInstanceID();
                    activeIds.Add(pid);

                    var state = ReadVisualZdo(p, p == localPlayer ? localSoul : null);
                    // 波 truebody-halo：本地玩家拿精确 soul.TrueBodyUntil，远端传 null 让它走估算
                    SyncOrbitRingsForPlayer(p, state, p == localPlayer ? localSoul : null);
                    if (p != localPlayer)
                    {
                        BeastMorph.SyncRemoteVisual(p, state);
                        // M7-05 切片三：远端玩家虚影重建（零新 ZDO 键，复用 soulId 同步）
                        SpiritPhantom.SyncRemote(p, state);
                        // A01（联机飞行镜像）：远端真身飞行状态喂给真身克隆体驱动。状态镜像每拍幂等重喂
                        // （不依赖单次事件，克隆体晚到下一拍也能补上）；本地玩家不走这条（自己直读 Source.m_flying）。
                        DdTrueFormAnimDriver.SetRemoteFlying(p, state.Flying);
                        // A05：远端换装补染（VisEquipment 换装钩子打标记，这里 4Hz 消费；无标记 O(1) 早退不做遍历，
                        // 有标记只补未染色的新 renderer。与上面飞行位互不读写，独立顺序调用）。
                        BeastTintFx.DrainPendingFor(p, BeastTintRules.IsTintModeActive(state.MorphMode >= 1, state.MorphMode >= 2));
                        // A2（2026-12-30 尘拍板）：器/辅助真身队友可见武器光膜——复用本拍 state（dd_vis_morph + SoulId，
                        // 零新 RPC / 零新 ZDO 键）；判据单源 Core WeaponGlowRemoteRules.ShouldGlow，不符合则内部清场。
                        WeaponGlowFx.SyncRemote(p, state);
                    }
                }

                var stale = new List<int>();
                foreach (var kv in s_orbitRings)
                {
                    if (!activeIds.Contains(kv.Key)) stale.Add(kv.Key);
                }
                for (int i = 0; i < stale.Count; i++)
                {
                    DestroyOrbitRings(stale[i]);
                    s_orbitStartedAt.Remove(stale[i]);
                    s_orbitSoulActiveSeen.Remove(stale[i]);
                    s_trueBodyHaloEndAt.Remove(stale[i]);
                    s_trueBodyHaloMorphSeen.Remove(stale[i]);
                    BeastMorph.PurgeRemote(stale[i]);
                    // 2026-12-30 A2：离场/退场的远端玩家光膜同步清场（还原克隆材质）
                    WeaponGlowFx.ClearRemote(stale[i]);
                }

                // 工单 01 遗留 #1 收口：清理不再只锚定魂环字典。0 环远端玩家（无任何魂环记录）离场时，
                // 形态残留字典（挂件/真身/基线/签名/kit）永远不在 s_orbitRings 里，旧循环会漏清理；
                // 这里直接并集 BeastMorph 全部追踪字典的 key，对不在场且非本机的 id 兜底 PurgeRemote。
                s_trackedIds.Clear();
                BeastMorph.CollectTrackedPlayerIds(s_trackedIds);
                int localId = localPlayer != null ? localPlayer.GetInstanceID() : 0;
                foreach (int trackedId in s_trackedIds)
                {
                    if (activeIds.Contains(trackedId) || trackedId == localId) continue;
                    BeastMorph.PurgeRemote(trackedId);
                    // 2026-12-30 A2：同循环兼清远端玩家光膜（保证 0 环/瞬间离场也不遗留克隆材质）
                    WeaponGlowFx.ClearRemote(trackedId);
                }
                // 2026-12-30 A2 兜底：不在当前在场集合的远端光膜登记一律还原（键不在任何其它追踪表时也能清）
                WeaponGlowFx.ClearRemoteAbsent(activeIds, localId);

                // 工单 09：重放 0.25s 窗口排队 / 收兜底 / 超时兜底（每 0.25s 一次）
                SpiritRingFloat.PumpPendingFloats();

                // M8-13a：定义同步客户端驱动（同一 0.25s 拍子；限速 0.25s/请求与此拍子对齐）。
                // 房主/单人/离线在内部直接返回，零包零成本。
                SkillRegistrySyncRuntime.Tick(Time.time);
                // B4：世界档案 0.25s 同拍驱动（只读传播 + 5s 节流落盘；异常由本方法既有 catch 收口）
                WorldProfileRuntime.Tick(localSoul);

                // M8-13e（G43）：队友技况状态位发送/清扫（同一 0.25s 拍子；去抖/心跳/TTL/预算收口
                // SkillStateBitRuntime，先发后扫保证同拍收到的包不被立即清掉）
                SkillStateBitRuntime.Tick(localPlayer, localSoul);
                // A02（联机视觉 Tier 1）：远端领域边界圈每拍清场/挂起（到期/施法者缺席或死亡/走远 64m）
                RemoteCastAreaRuntime.Tick();
            }
            catch (Exception e)
            {
                WorldProfileRuntime.HandleHostCatch(e);
                DouluoPlugin.Log.LogWarning("[Coop] TickVisualMirror failed: " + e.Message);
            }
        }

        /// <summary>
        /// C5（需求 truebody-v1 §C5）：给**每个远端玩家**刷一次本体隐藏账本（A2 增量扫描的远端版）。
        /// 只读不写：全调用路径都是 <see cref="BeastMorph.RefreshHiddenVisuals"/>，不改其内部判定。
        /// <para>
        /// 调用频率（8 人房）：本地玩家不在本循环内，最多 7 个远端；单一 10Hz 计时器
        /// ⇒ 7 × 10 = **70 次/秒**。非真身玩家每次只是 1 次字典 TryGetValue（账本无键即 O(1) 返回），
        /// 真正扫 Visual 子树（GetComponentsInChildren）的只有真身期那一两个，最坏 7 个全在真身期时
        /// 70 次全量扫描/秒，与本地 A2 的 10 次/秒同量级且远低于 60fps 逐帧扫。
        /// </para>
        /// </summary>
        private static void RefreshRemoteHiddenVisuals(Player localPlayer)
        {
            try
            {
                var players = Player.GetAllPlayers();
                int appended = 0;
                for (int i = 0; i < players.Count; i++)
                {
                    var p = players[i];
                    // 本地玩家走 SkillSystem.TickTrueBody 那条 10Hz 路（自己不重复扫）
                    if (p == null || p == localPlayer) continue;
                    appended += BeastMorph.RefreshHiddenVisuals(p);
                }
                // 换装频繁，这条探针只进 Debug（装包 LogLevels 不含 Debug ⇒ 零磁盘开销）
                if (appended > 0)
                {
                    DouluoPlugin.Log.LogDebug("[Coop] 远端本体隐藏账本追加 " + appended + " 个 Renderer（队友真身期换装）");
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RefreshRemoteHiddenVisuals failed: " + e.Message);
            }
        }

        // 本地形态位单真源：真身（时间窗内或克隆在）> 附体（BeastForm 或魂兽爪）> 无。
        // WriteLocalVisualZdo 与 ReadVisualZdo 本地回退共用，确保写端/读端口径逐位一致。
        private static int ComputeLocalMorphMode(SoulState soul)
        {
            if (soul == null) return 0;
            if (Time.time < soul.TrueBodyUntil || BeastMorph.TrueActive) return 2;
            if (BeastForm.Active || SkillSystem.ClawsActive) return 1;
            return 0;
        }

        // 本地体型合成与染色打包单真源（工单 01 遗留 #3 收口）：写端与本地回退共用，
        // 彻底消除原 25 行重复取数；染色不再经 Unity Color 中转（BeastTint → Color → BeastTint 绕路），
        // 直接查 BeastFormRules.TintFor(soulId)（读 wuhun.csv tint_rgb 唯一真源）后 ToColor24 打包。
        private static void ComputeLocalVisualScaleAndTint(Player player, string soulId, int morphMode, out int scaleByte, out int tintPacked)
        {
            scaleByte = 0;
            tintPacked = 0;
            if (player == null || morphMode <= 0 || player.IsDead() || string.IsNullOrEmpty(soulId)) return;

            float currentY = player.transform.localScale.y;
            float worldScale;
            if (!float.IsNaN(currentY) && !float.IsInfinity(currentY) && currentY > 1.001f)
            {
                worldScale = currentY;
            }
            else if (morphMode == 1 && !BeastForm.Active)
            {
                // M4 工单 02 整改 R1：仅剩 30s 限时兽魂爪（SkillSystem.ClawsActive）激活、无附体/真身时，
                // 玩家本地实际 scale 仍是 1.0。不再错误套用 BeastFormRules.FormScale(soulId) 写 visScale=1.42，
                // 诚实输出 1.0（scaleByte = 0），使发送侧 ZDO visScale 与玩家本地实际 scale 100% 吻合。
                worldScale = 1.0f;
            }
            else
            {
                // 兜底合成：真身倍率按武魂类别取（BeastScaleRules.TrueBodyVisualScaleFor 单源）——
                // 器真身在本地不放大（1.0）⇒ 远端也不得凭空放大器（旧写死 1.3f 的双端不一致缺陷）；
                // 兽/Boss = 1.3f，附体+真身 1.42×1.3=1.846f；只附体 1.42f。
                bool formActive = BeastForm.Active || SkillSystem.ClawsActive || morphMode == 1;
                worldScale = BeastScaleRules.Compose(
                    Scale3.One,
                    BeastFormRules.FormScale(soulId),
                    morphMode >= 2 ? BeastScaleRules.TrueBodyVisualScaleFor(soulId, null) : 1f,
                    formActive).Y;
            }
            scaleByte = PlayerVisualZdoCodec.QuantizeScale(worldScale);
            tintPacked = BeastFormRules.TintFor(soulId).ToColor24();
        }

        // A01（联机飞行镜像）：本地飞行状态边沿即时落 ZDO（不新增 RPC，只写既有 dd_vis_fly 键）。
        // 为什么不能只靠 4Hz 镜像写：起飞/降落边沿可能短于一个写拍（0.25s 内起降），只靠拍子采样会
        // 整次丢掉起飞/落地动画，且落地要多等最多 0.25s 才落盘。边沿立即写同一键，4Hz 镜像仍会幂等兜底。
        // 调用点只在 TrueBodyFlight 的飞行边沿（真身态内）；通用判空早退，不新增 catch（Gate b）。
        public static void WriteLocalFlyingVisual(Player player)
        {
            if (player == null) return;
            var nv = player.GetComponent<ZNetView>();
            if (nv == null || !nv.IsValid() || !nv.IsOwner()) return;
            var zdo = nv.GetZDO();
            if (zdo == null) return;
            bool flying = player.m_flying;
            if (zdo.GetBool(PlayerVisualZdoCodec.KeyFlying, false) != flying)
                zdo.Set(PlayerVisualZdoCodec.KeyFlying, flying);
        }

        private static void WriteLocalVisualZdo(Player player, SoulState soul)
        {
            var nv = player.GetComponent<ZNetView>();
            if (nv == null || !nv.IsValid() || !nv.IsOwner()) return;
            var zdo = nv.GetZDO();
            if (zdo == null) return;

            float maxHp = Mathf.Max(1f, player.GetMaxHealth());
            float ratio = player.IsDead() ? 0f : Mathf.Clamp01(player.GetHealth() / maxHp);
            bool active = SkillSystem.IsSoulActive(soul, player);
            int morph = ComputeLocalMorphMode(soul);
            string ringsCsv = PlayerVisualZdoCodec.FormatRingYears(soul.Rings);

            // 体型缩放（8-bit 量化）与身体染色（24-bit RGB）展示位：仅变身中且存活时写入；
            // 与 ReadVisualZdo 的本地回退分支共用 ComputeLocalVisualScaleAndTint 单一真源（工单 01 遗留 #3）。
            int scaleByte;
            int tintPacked;
            ComputeLocalVisualScaleAndTint(player, soul.SoulId ?? "", morph, out scaleByte, out tintPacked);

            if (Mathf.Abs(zdo.GetFloat(PlayerVisualZdoCodec.KeyHealthRatio, -1f) - ratio) > 0.01f)
                zdo.Set(PlayerVisualZdoCodec.KeyHealthRatio, ratio);
            if (zdo.GetBool(PlayerVisualZdoCodec.KeySoulActive, false) != active)
                zdo.Set(PlayerVisualZdoCodec.KeySoulActive, active);
            if (zdo.GetString(PlayerVisualZdoCodec.KeySoulId, "") != (soul.SoulId ?? ""))
                zdo.Set(PlayerVisualZdoCodec.KeySoulId, soul.SoulId ?? "");
            if (zdo.GetInt(PlayerVisualZdoCodec.KeyMorphMode, 0) != morph)
                zdo.Set(PlayerVisualZdoCodec.KeyMorphMode, morph);
            if (zdo.GetInt(PlayerVisualZdoCodec.KeyScale, 0) != scaleByte)
                zdo.Set(PlayerVisualZdoCodec.KeyScale, scaleByte);
            if (zdo.GetInt(PlayerVisualZdoCodec.KeyTint, 0) != tintPacked)
                zdo.Set(PlayerVisualZdoCodec.KeyTint, tintPacked);
            // M7-05 齿轮：虚影唤出声音/亮相摆动作选择索引导出（0=自动；本地 json 名字 → 排序名表索引 → 字节）
            int sndByte = SpiritPhantom.ChoiceSndWireByte(soul.SoulId ?? "");
            int poseByte = SpiritPhantom.ChoicePoseWireByte(soul.SoulId ?? "");
            if (zdo.GetInt(PlayerVisualZdoCodec.KeySnd, 0) != sndByte)
                zdo.Set(PlayerVisualZdoCodec.KeySnd, sndByte);
            if (zdo.GetInt(PlayerVisualZdoCodec.KeyPose, 0) != poseByte)
                zdo.Set(PlayerVisualZdoCodec.KeyPose, poseByte);
            if (zdo.GetString(PlayerVisualZdoCodec.KeyRingYears, "") != ringsCsv)
                zdo.Set(PlayerVisualZdoCodec.KeyRingYears, ringsCsv);
            // A01（联机飞行镜像）：第 10 个键追加末尾。只在真身态写 m_flying（EncodeFlying 单源把关），
            // 比较后再写 ⇒ 值与旧 ZDO 相同时零脏标记、不增加带宽。
            bool flying = PlayerVisualZdoCodec.EncodeFlying(player.m_flying, morph);
            if (zdo.GetBool(PlayerVisualZdoCodec.KeyFlying, false) != flying)
                zdo.Set(PlayerVisualZdoCodec.KeyFlying, flying);
            if (zdo.GetInt(WorldHookRuntime.ZdoPlayerLevelKey, -1) != soul.Level)
                zdo.Set(WorldHookRuntime.ZdoPlayerLevelKey, soul.Level);
            if (zdo.GetInt(WorldHookRuntime.ZdoPlayerRingsKey, -1) != soul.RingsAbsorbed)
                zdo.Set(WorldHookRuntime.ZdoPlayerRingsKey, soul.RingsAbsorbed);
            float w15Until = WorldHookRuntime.W15BonusUntilNet(soul);
            if (Mathf.Abs(zdo.GetFloat(WorldHookRuntime.ZdoW15BonusUntilKey, 0f) - w15Until) > 0.1f)
                zdo.Set(WorldHookRuntime.ZdoW15BonusUntilKey, w15Until);
            float w17Until = WorldHookRuntime.W17BonusUntilNet(soul);
            if (Mathf.Abs(zdo.GetFloat(WorldHookRuntime.ZdoW17BonusUntilKey, 0f) - w17Until) > 0.1f)
                zdo.Set(WorldHookRuntime.ZdoW17BonusUntilKey, w17Until);
        }

        public static bool TryResolveRemotePlayerHealthRatio(Player player, float vanillaRatio, out float resolvedRatio)
        {
            resolvedRatio = vanillaRatio;
            if (player == null) return false;
            if (player.IsDead())
            {
                resolvedRatio = 0f;
                return true;
            }
            var nv = player.GetComponent<ZNetView>();
            var zdo = (nv != null && nv.IsValid()) ? nv.GetZDO() : null;
            if (zdo == null) return false;

            float synced = zdo.GetFloat(PlayerVisualZdoCodec.KeyHealthRatio, -1f);
            bool hasSynced = synced >= 0f;
            if (!hasSynced) return false;

            resolvedRatio = PlayerVisualZdoCodec.ResolveRemoteHealthRatio(false, synced, true, vanillaRatio);
            return true;
        }

        public static PlayerVisualState ReadVisualZdo(Player player, SoulState fallbackLocalSoul = null)
        {
            var nv = player != null ? player.GetComponent<ZNetView>() : null;
            var zdo = (nv != null && nv.IsValid()) ? nv.GetZDO() : null;
            if (zdo == null)
            {
                if (fallbackLocalSoul != null)
                {
                    // 与 WriteLocalVisualZdo 共用同一套形态位与缩放/染色单真源（工单 01 遗留 #3 收口）
                    int morph = ComputeLocalMorphMode(fallbackLocalSoul);
                    int scaleByte;
                    int tintPacked;
                    ComputeLocalVisualScaleAndTint(player, fallbackLocalSoul.SoulId ?? "", morph, out scaleByte, out tintPacked);
                    return new PlayerVisualState
                    {
                        HealthRatio = 1f,
                        SoulActive = SkillSystem.IsSoulActive(fallbackLocalSoul, player),
                        SoulId = fallbackLocalSoul.SoulId ?? "",
                        MorphMode = morph,
                        RingYears = PlayerVisualZdoCodec.ParseRingYears(PlayerVisualZdoCodec.FormatRingYears(fallbackLocalSoul.Rings)),
                        ScaleByte = scaleByte,
                        TintPacked = tintPacked,
                        SndByte = SpiritPhantom.ChoiceSndWireByte(fallbackLocalSoul.SoulId ?? ""),
                        PoseByte = SpiritPhantom.ChoicePoseWireByte(fallbackLocalSoul.SoulId ?? ""),
                        Flying = PlayerVisualZdoCodec.EncodeFlying(player != null && player.m_flying, morph)
                    };
                }
                return new PlayerVisualState();
            }

            float rawRatio = zdo.GetFloat(PlayerVisualZdoCodec.KeyHealthRatio, -1f);
            float resolvedRatio = PlayerVisualZdoCodec.ResolveRemoteHealthRatio(
                player != null && player.IsDead(),
                rawRatio,
                rawRatio >= 0f,
                1f);
            int morphMode = zdo.GetInt(PlayerVisualZdoCodec.KeyMorphMode, 0);
            // A01（联机飞行镜像）：旧 9 键报文无 dd_vis_fly，GetBool 缺省回落 false ⇒ DecodeFlying 得 false，不崩。
            bool storedFlying = zdo.GetBool(PlayerVisualZdoCodec.KeyFlying, false);

            return new PlayerVisualState
            {
                HealthRatio = resolvedRatio,
                SoulActive = zdo.GetBool(PlayerVisualZdoCodec.KeySoulActive, false),
                SoulId = zdo.GetString(PlayerVisualZdoCodec.KeySoulId, ""),
                MorphMode = morphMode,
                RingYears = PlayerVisualZdoCodec.ParseRingYears(zdo.GetString(PlayerVisualZdoCodec.KeyRingYears, "")),
                ScaleByte = zdo.GetInt(PlayerVisualZdoCodec.KeyScale, 0),
                TintPacked = zdo.GetInt(PlayerVisualZdoCodec.KeyTint, 0),
                SndByte = zdo.GetInt(PlayerVisualZdoCodec.KeySnd, 0),
                PoseByte = zdo.GetInt(PlayerVisualZdoCodec.KeyPose, 0),
                Flying = PlayerVisualZdoCodec.DecodeFlying(storedFlying, morphMode)
            };
        }

        public static int OrbitRingCountFor(Player player)
        {
            if (player == null) return 0;
            List<GameObject> list;
            return s_orbitRings.TryGetValue(player.GetInstanceID(), out list) ? list.Count : 0;
        }

        /// <summary>工单 09 探针：身周魂环演出已开启时长（秒）；未开启返回 -1。</summary>
        public static float OrbitElapsedSecondsFor(Player player)
        {
            if (player == null) return -1f;
            float startedAt;
            if (!s_orbitStartedAt.TryGetValue(player.GetInstanceID(), out startedAt)) return -1f;
            return Mathf.Max(0f, Time.time - startedAt);
        }

        /// <summary>工单 09 探针：当前玩家身周魂环节点只读快照（不碰内部字典）。</summary>
        public static IReadOnlyList<GameObject> OrbitRingObjectsFor(Player player)
        {
            if (player == null) return Array.Empty<GameObject>();
            List<GameObject> list;
            if (!s_orbitRings.TryGetValue(player.GetInstanceID(), out list)) return Array.Empty<GameObject>();
            return new List<GameObject>(list);
        }

        /// <summary>工单 09（F1）：只读查询该玩家是否处于「身周魂环演出激活」状态（s_orbitSoulActiveSeen 缓存，TickVisualMirror 每 0.25s 更新）。</summary>
        public static bool IsOrbitSoulActive(Player player)
        {
            if (player == null) return false;
            bool active;
            return s_orbitSoulActiveSeen.TryGetValue(player.GetInstanceID(), out active) && active;
        }

        /// <summary>
        /// 工单 09 探针：无条件执行一次本地视觉镜像同步（绕过 0.25s 节流），
        /// 供 dd_orbit 确定性观察 SoulActive 边沿与两段式时间轴起点。
        /// </summary>
        public static void ForceVisualSync(Player localPlayer, SoulState localSoul)
        {
            if (localPlayer == null) return;
            try
            {
                WriteLocalVisualZdo(localPlayer, localSoul);
                var state = ReadVisualZdo(localPlayer, localSoul);
                SyncOrbitRingsForPlayer(localPlayer, state, localSoul);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] force visual sync failed: " + e.Message);
            }
        }

        private static void SyncOrbitRingsForPlayer(Player p, PlayerVisualState state, SoulState localSoul)
        {
            int pid = p.GetInstanceID();
            bool want = state.SoulActive && state.RingYears != null && state.RingYears.Length > 0 && !p.IsDead();
            List<GameObject> existing;
            s_orbitRings.TryGetValue(pid, out existing);

            // SoulActive false->true 边沿跳变：本地与远端队友双端本地触发两段式演出，零新增网络包
            bool seenActive;
            s_orbitSoulActiveSeen.TryGetValue(pid, out seenActive);
            if (state.SoulActive && !seenActive)
            {
                s_orbitStartedAt[pid] = Time.time;
                DouluoPlugin.Log.LogInfo("[Coop] orbit performance started pid=" + pid + " rings=" + state.RingYears.Length);
            }
            s_orbitSoulActiveSeen[pid] = state.SoulActive;

            if (!want)
            {
                // 关闭武魂 / 阵亡 / 无环：立即销毁全部环子节点并清零演出计时（材质/网格由 DdSoulRingCleanup 释放）
                if (existing != null && existing.Count > 0) DestroyOrbitRings(pid);
                else SpiritRingFloat.ClearPlayerState(pid); // 工单 09（F1）：无环但可能仍有排队/浮起状态（如开魂 0.25s 窗口内又关魂）
                s_orbitStartedAt.Remove(pid);
                // 波 truebody-halo：同一处清掉本玩家光环估算（无环即无真身可言，不保留跨魂状态）
                s_trueBodyHaloEndAt.Remove(pid);
                s_trueBodyHaloMorphSeen.Remove(pid);
                return;
            }

            float startedAt;
            if (!s_orbitStartedAt.TryGetValue(pid, out startedAt))
            {
                startedAt = Time.time;
                s_orbitStartedAt[pid] = startedAt;
            }

            if (existing != null && existing.Count == state.RingYears.Length)
            {
                bool allValid = true;
                for (int i = 0; i < existing.Count; i++)
                {
                    if (existing[i] == null) { allValid = false; break; }
                }
                if (allValid)
                {
                    // 波 truebody-halo：环数未变也要每拍喂一次真身态（否则真身开启/结束时光环不响应；本拍无变化时
                    // SetTrueBodyHalo 只在取值不变时保持现状，不重置进/出场过渡）
                    SyncTrueBodyRingHalo(p, state, existing, localSoul);
                    return; // 环数未变：各环控制器按同一 startedAt 自驱动
                }
            }

            // 环数变更（吸环/换环）：重建环集但沿用原演出起点，新环直接落在当前时间轴位置平滑同步
            // 3→4 低环腰位（低环数腰位波）：锥顶目标从 [0.68/0.90/1.12] 突变到 [0.28/0.50/0.72/0.94]，
            // 直接重建会让旧 3 环整队下坠瞬移。重建前先抓旧环集最后一帧「实际应用世界位」，重建后逐个注入新控制器
            // 做 0.25s 平滑接力（新加的第 4 环无旧位可接，直接落当前时轴位）。
            // 本地玩家与远端队友走的是同一个 SyncOrbitRingsForPlayer（远端 RingYears 来自 ZDO）⇒ 双端行为一致。
            float[] prevAppliedHeights = null;
            float[] prevAppliedRadii = null;
            int prevCount = existing != null ? existing.Count : 0;
            if (prevCount > 0)
            {
                var ha = new float[prevCount];
                var ra = new float[prevCount];
                bool captured = true;
                for (int i = 0; i < prevCount; i++)
                {
                    var oldCtl = existing[i] != null ? existing[i].GetComponent<DdSoulRingOrbitController>() : null;
                    // 旧环已被外部销毁 / 还没跑过任何一帧（同帧连建）→ 无真实旧位可续，放弃接力（回退为直落新位）
                    if (oldCtl == null || !oldCtl.TryGetAppliedPose(out ha[i], out ra[i])) { captured = false; break; }
                }
                if (captured)
                {
                    prevAppliedHeights = ha;
                    prevAppliedRadii = ra;
                }
            }
            DestroyOrbitRings(pid);
            int n = state.RingYears.Length;
            var created = new List<GameObject>(n);
            for (int i = 0; i < n; i++)
            {
                int yr = state.RingYears[i];
                // 年份色已内置进双层视觉（MonsterYear.RingBodyColor/RingGlowColor），不再传去饱和的 HudTierColor；
                // 环序 i 选择 3 档分桶共享贴图（内 0..2 / 中 3..5 / 外 6..8），radius=可见环带中心世界半径（常驻基准）
                var go = SoulRingVisual.Create(yr, SoulRingOrbitTimeline.PersistentRadiusBaseMeters, i);
                go.name = "dd_orbit_ring_" + i;
                go.transform.SetParent(p.transform, false);
                go.transform.localRotation = Quaternion.identity; // 平放贴地同心环
                // 首帧前即按父级 lossyScale 反除补偿初值，避免兽魂附体/真身缩放下的首帧闪烁跳变
                ApplyOrbitScaleCompensation(go, p.transform, SoulRingOrbitTimeline.RiseStartHeightMeters, SoulRingOrbitTimeline.PersistentRadiusBaseMeters);
                var spin = go.GetComponent<DdSoulRingSpin>();
                if (spin != null) spin.enabled = false; // 位置/自转/微浮全部交给演出控制器
                var ctl = go.GetComponent<DdSoulRingOrbitController>();
                if (ctl != null)
                {
                    ctl.RingIndex = i;
                    ctl.RingCount = n;
                    ctl.StartTime = startedAt;
                    ctl.HoldDuration = DouluoPlugin.OrbitHoldSeconds;
                    // 接力：旧环集存在同序环时从旧应用世界位平滑过渡到新时轴位（必须在 enabled = true 之前，
                    // 否则 OnEnable 首帧同步会先把新目标位写进 transform、错过接力）
                    if (prevAppliedHeights != null && i < prevAppliedHeights.Length)
                    {
                        ctl.SeedConeRetarget(prevAppliedHeights[i], prevAppliedRadii[i]);
                    }
                    ctl.DriveTimeline = true;
                    ctl.enabled = true;
                }
                created.Add(go);
            }
            s_orbitRings[pid] = created;
            SyncTrueBodyRingHalo(p, state, created, localSoul);
        }

        // 波 truebody-halo：每拍把真身态喂给第 7 环控制器（零新增 ZDO/RPC/cfg：数据全来自既有的 dd_vis_morph 与本地 soul）。
        // 口径（简报 §4.3）：
        //  - 只覆盖器/辅助档（兽/Boss 真身已有大型变身，不覆盖）：类别一律走 TrueBodyRingHaloRules.IsEligible
        //    （内部 ArchetypeRules.Classify + id 白名单/前缀，本地与远端同一个谓词，不读 category）；
        //  - 本地玩家取精确值 soul.TrueBodyUntil；远端只能用「首次看到 morph==2 的时刻 + 房主锁 cfg 真身秒数」
        //    估算，且估算只在上升沿锚定一次（每拍重算会把剩余比例永远顶回 100%）；
        //  - morph 回 0 / 到期 / 环数不足 7 / 非器辅助档 → 一律喂 false，由控制器走 0.45s 回落（不瞬隐）。
        private static void SyncTrueBodyRingHalo(Player p, PlayerVisualState state, List<GameObject> rings, SoulState localSoul)
        {
            if (p == null || state == null || rings == null) return;
            int pid = p.GetInstanceID();

            // morph 边沿状态先落库：远端估算锚点靠「上一次看到的 morph」判断是否上升沿
            int seenMorph;
            s_trueBodyHaloMorphSeen.TryGetValue(pid, out seenMorph);
            s_trueBodyHaloMorphSeen[pid] = state.MorphMode;

            // 形态位归一：>= 2 一律按真身（与 BeastFormRules.PlanRemoteVisual、BeastMorph.SyncRemoteVisual
            // 同一口径：未知高位不得被当成「非真身」把环横回去）
            bool eligible = state.MorphMode >= 2
                && rings.Count >= TrueBodyRingHaloRules.RequiredRingCount
                && TrueBodyRingHaloRules.IsEligible(state.SoulId, null);

            bool active = false;
            float endAt = -1f;
            float duration = 0f;
            if (eligible)
            {
                // 真身时长单真源：cfg 房主锁值经 BalanceClampRules 钳位（与 SkillSystem 开启真身时用的是同一个数）
                duration = BalanceClampRules.TrueBodyDurationSeconds(DouluoPlugin.CfgTrueBodySeconds?.Value);
                if (localSoul != null)
                {
                    // 本地：唯一口径 Time.time < soul.TrueBodyUntil，精确到帧（不经估算）
                    endAt = localSoul.TrueBodyUntil;
                    active = Time.time < endAt;
                }
                else
                {
                    // 远端：只在 morph 0/1→2 的上升沿锚定结束时刻，之后每拍沿用已锚定值（seenMorph 同走 >= 2 口径）
                    float estEnd;
                    if (seenMorph < 2 || !s_trueBodyHaloEndAt.TryGetValue(pid, out estEnd))
                    {
                        estEnd = Time.time + duration;
                    }
                    s_trueBodyHaloEndAt[pid] = estEnd;
                    endAt = estEnd;
                    active = Time.time < estEnd;
                }
            }

            if (!active)
            {
                endAt = -1f;
            }
            // 锚点只在「不再满足竖环条件」时丢（morph 回 0/1、或环数/类别不满足）：
            // 远端估算到期而 morph 仍停在 2（发端卡帧/断线）时**必须保留**已过期的锚点，
            // 否则下一拍又会重新锚成 now+duration，环次次「活过一个整真身」——即简报点名要防的「顶回满」。
            if (!eligible) s_trueBodyHaloEndAt.Remove(pid);

            if (rings.Count >= TrueBodyRingHaloRules.RequiredRingCount)
            {
                GameObject haloRing = rings[TrueBodyRingHaloRules.RingIndex];
                var ctl = haloRing != null ? haloRing.GetComponent<DdSoulRingOrbitController>() : null;
                if (ctl != null) ctl.SetTrueBodyHalo(active, endAt, duration);
            }
        }

        // 首帧前初值补偿：与 DdSoulRingOrbitController 同一套反除公式，保证环落地首帧与后续自驱动无缝衔接
        private static void ApplyOrbitScaleCompensation(GameObject go, Transform parent, float heightMeters, float radiusMeters)
        {
            Vector3 parentScale = parent != null ? parent.lossyScale : Vector3.one;
            float localY, lsx, lsy, lsz;
            SoulRingOrbitTimeline.CompensateParentScale(
                heightMeters, radiusMeters, parentScale.x, parentScale.y, parentScale.z,
                out localY, out lsx, out lsy, out lsz);
            go.transform.localPosition = new Vector3(0f, localY, 0f);
            // 缩放单一真源：两层盘（starburst/glow）同步反除父级缩放，glow 层径向再乘 GlowRadiusScale
            SoulRingVisual.ApplyDiscScale(go.transform, lsx, lsy, lsz);
        }

        private static void DestroyOrbitRings(int pid)
        {
            List<GameObject> list;
            if (!s_orbitRings.TryGetValue(pid, out list)) return;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null) UnityEngine.Object.Destroy(list[i]);
            }
            list.Clear();
            s_orbitRings.Remove(pid);
            // 工单 09（F1）：环销毁同时清该玩家浮起状态（关魂/阵亡/环数变更/离场共用此路径）
            SpiritRingFloat.ClearPlayerState(pid);
        }

        private static void ClearAllOrbitRings()
        {
            foreach (var kv in s_orbitRings)
            {
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    if (kv.Value[i] != null) UnityEngine.Object.Destroy(kv.Value[i]);
                }
                kv.Value.Clear();
            }
            s_orbitRings.Clear();
            s_orbitStartedAt.Clear();
            s_orbitSoulActiveSeen.Clear();
            s_trueBodyHaloEndAt.Clear();
            s_trueBodyHaloMorphSeen.Clear();
        }
    }

    // 非 ZDO Owner 客机等待原子移交（DdRequestLootOwn）后再封装，防止并发双方同时生成封存魂环
    public sealed class DdPendingPackage : MonoBehaviour
    {
        private Player _player;
        private ItemDrop _drop;
        private float _deadline;
        private bool _done;

        public void Begin(Player player, ItemDrop drop)
        {
            _player = player;
            _drop = drop;
            _deadline = Time.time + CoopRules.GroundRingOwnershipWaitSeconds;
            _done = false;
        }

        void Update()
        {
            if (_done) return;
            if (_drop == null || _player == null || _player.IsDead())
            {
                _done = true;
                Destroy(this);
                return;
            }
            if (SoulRing.IsGroundDropConsumed(_drop))
            {
                _done = true;
                if (_player == Player.m_localPlayer)
                {
                    DouluoPlugin.ShowMsg("该魂环已被他人收取或吸收");
                }
                Destroy(this);
                return;
            }
            var nv = _drop.GetComponent<ZNetView>();
            if (nv != null && nv.IsValid() && nv.IsOwner())
            {
                _done = true;
                SoulRing.TryPackageGroundRing(_player, _drop);
                Destroy(this);
                return;
            }
            if (Time.time >= _deadline)
            {
                _done = true;
                DouluoPlugin.Log.LogInfo("[Coop] Package ownership arbitration timed out; cancelled.");
                if (_player == Player.m_localPlayer)
                {
                    DouluoPlugin.ShowMsg("归属校验超时或已被他人拾取，请重试");
                }
                Destroy(this);
            }
        }
    }
}
