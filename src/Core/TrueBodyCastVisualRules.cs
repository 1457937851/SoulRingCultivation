using System;

namespace DouluoDalu
{
    // C2（需求真源 .scratch/truebody-v1/requirements.md §C2）：远端可见施法动作（**仅槽 1-6**）。
    //
    // 病灶：真身期槽 1-6 在 SkillSystem.Cast 的 truebody 分支提前 return 到
    // TrueBodyInput.CastMonsterSkill，根本走不到 SkillSystem 里的 SendSkillCastVisual ⇒
    // 施法动画只在本机克隆体上播（TrueFormCastRuntime.Play → DdTrueFormAnimDriver.TriggerForSource），
    // 队友眼里他站着不动就把技能放完了。
    //
    // 本文件只做**纯判定**（零 Unity / BepInEx 依赖，可离线单测），三个问题各一个出口：
    //   ① 发送端：这次施放要不要发？—— <see cref="ShouldSend"/>（槽位 ∧ 本地玩家 ∧ 联机 ∧ ZDOID 有效）
    //   ② 动作键：这个 (soulId, slot) 在本端映射里挂的是哪条键？—— <see cref="ResolveActionKey"/>
    //      机制位取 MechanicKey、普通槽取 SkillId，与 TrueBodyInput.CastMonsterSkill 的分流**逐位一致**；
    //      不同源就会出现「本地放 A 招、远端演 B 招」。
    //   ③ 触发器：(soulId, slot) → 候选 trigger 数组 —— <see cref="TriggersForSlot"/>（表本身仍在
    //      TrueFormCastAnimRules 单源，本文件只做「槽 → 键」的桥，禁第二份触发名副本）。
    //
    // 红线：零新 ZDO 键、零新 RPC、零新 payload 字段 —— 载荷完全复用既有 DdSkillCastVisual
    //（<ZDOID,int,int>，order = 负哨兵 <see cref="SentinelOrder"/> + slot，域分析见该常量的注释）。
    // 鼠标左/右键（key = -1/-2）无法由 slot 推导，本单不做。
    public static class TrueBodyCastVisualRules
    {
        /// <summary>
        /// 真身直发包的**哨兵 order**（唯一判别位，载荷仍是既有 <c>&lt;ZDOID,int,int&gt;</c>，零新字段）。
        /// <para>
        /// **为何不能用 0**（R2-1 更正，之前的推论已被上游否定，这里如实重写）：
        /// 存档解码层已经把 0 堵死 —— <c>Core/SoulSaveCodec.cs:441-454</c> 先钳 slot ≥ 1，
        /// 再 <c>int order = slot; if (parsedOrder &gt; 0) order = parsedOrder;</c>（**只接受正数**）
        /// ⇒ 落到 <c>SkillSystem.cs</c> 的 <c>SendSkillCastVisual(player, active.Order, active.Slot)</c> 的
        /// 存档 Order 恒 ≥ 1。所以 0 并**不是**因为“会被普通施法误发”而危险（旧说法错误，已作废）。
        /// </para>
        /// <para>
        /// **真正的异常域是 G44 槽位重绑的替身负键**：<c>SkillSlotRebindRules.TempOrderFor(slot)
        /// = TempOrderBase(-1000) - slot</c> ⇒ **-1001..-1009**；<c>SkillSystem.cs:2248-2253</c> 在槽重绑
        /// 窗口内把 <c>active</c> 换成替身身份，随后从 <c>:2284</c> 发出 ⇒ 普通施法包**今天就已在发 -1001..-1009**。
        /// 判别式因此必须是“精确等于哨兵”，绝不能用 <c>order &lt;= 0</c> / <c>order == 0</c> 这类
        /// 带值域的判断（那会把 G44 替身包错认成真身包）。
        /// </para>
        /// <para>
        /// **为何 -1 安全**（两个域都不撞）：
        /// ① 存档域 = 1..9（归一化上限 MaxSkills，见 <c>SoulSaveCodec</c> 与 <c>SkillSystem.NormalizeLearned</c>）；
        /// ② G44 域 = -1001..-1009（<c>TempOrderBase - slot</c>，slot ∈ 1..9）。
        /// -1 落在两者之间的空闲区间；且旧端（没有本单代码）收到本包只会走
        /// <c>SpiritRingFloat.OnRemoteSkillCast → SpiritRingFloatRules.RingIndexForSkill(order, slot)</c>，
        /// 其口径是 <c>order &gt; 0 ? order : slot</c> ⇒ -1 与 0 **表现完全一致**（环序退回 slot、浮同一条环），
        /// 旧端零退化、不抛也不读越界。
        /// </para>
        /// </summary>
        public const int SentinelOrder = -1;

        /// <summary>
        /// 本包是不是真身直发包（消费端**最前面**的判别，命中不了就完全走旧行为）。
        /// 单独抽出来的用意：这个判别将来只能在这里改，绝不允许消费端写 <c>order == 0</c> 之类的裸比较。
        /// </summary>
        public static bool IsTrueBodyCastPacket(int order)
        {
            return order == SentinelOrder;
        }
        /// <summary>
        /// 本 RPC 覆盖的槽位上限（= <see cref="TrueBodyInputRules.MonsterSlotCount"/>，槽 1-6；槽 6 目前恒空）。
        /// 禁写字面量 6：槽数改了这里必须跟着改，否则会出现「本地能按、远端不发」的静默缺口。
        /// </summary>
        public const int MaxCoveredSlot = TrueBodyInputRules.MonsterSlotCount;

        /// <summary>
        /// 槽位是否落在「真身施法演出同步」的覆盖范围内（仅槽 1..6）。
        /// 鼠标左/右键走的是 key = -1 / -2 的**负数运行时键**，远端无法由 slot 反推是哪个键位，
        /// 本单明确不做（需求 §C2：「需新协议，留多协议档」）⇒ 这两个键在这里天然被挡住。
        /// </summary>
        public static bool IsCoveredSlot(int slot)
        {
            return slot >= 1 && slot <= MaxCoveredSlot;
        }

        /// <summary>
        /// 发送守卫：四条全真才发。宿主把 ZNet 事实（是否本地玩家 / 有没有 peer / ZDOID 是否有效）
        /// 以布尔喂进来，本文件保持零 Unity 依赖。
        /// 顺序按「最便宜的判定优先」，热路径上每条都是常数时间。
        /// </summary>
        public static bool ShouldSend(int slot, bool isLocalPlayer, bool hasPeers, bool hasValidZdoId)
        {
            if (!IsCoveredSlot(slot)) return false;
            if (!isLocalPlayer) return false;
            if (!hasPeers) return false;   // 单机零包（与既有一切联机广播同口径）
            return hasValidZdoId;
        }

        /// <summary>
        /// 该 (soulId, slot) 在本地映射里挂的**动作键**：机制位取 MechanicKey，普通槽取 SkillId。
        /// 未映射 / 越界 / 缺口位（两串都空）→ 空串。
        /// 分流口径与 <see cref="TrueBodyInputRules.SlotBinding"/> 的消费方 TrueBodyInput.CastMonsterSkill
        /// **必须同源**（先 MechanicKey、后 SkillId）：远端按本函数反解的键必须就是本地真正播的那条。
        /// </summary>
        public static string ResolveActionKey(string soulId, int slot)
        {
            if (!IsCoveredSlot(slot)) return "";
            var binding = TrueBodyInputRules.SlotBinding(soulId, slot);
            if (binding == null) return "";
            if (binding.Value.IsMechanic) return binding.Value.MechanicKey ?? "";
            return binding.Value.SkillId ?? "";
        }

        /// <summary>
        /// (soulId, slot) → 候选 trigger 数组（按表内既有顺序）。
        /// 未映射 / 缺口位 / 动作键为空 / 表里未登记 / 登记空行 ⇒ **空数组**（运行时据此零开销短路，
        /// 与本地 TrueFormCastRuntime.Play 完全同一口径：不打 trigger、不写日志 = 没有动作就什么也不做）。
        /// </summary>
        public static string[] TriggersForSlot(string soulId, int slot)
        {
            string key = ResolveActionKey(soulId, slot);
            if (key.Length == 0) return Array.Empty<string>();
            return TrueFormCastAnimRules.TriggersFor(soulId, key);
        }

        /// <summary>
        /// 解析落空的**原因名**（debug 日志用；空串 = 解析成功、有候选可试）。
        /// 为什么要把「为什么没动作」拆成名字：远端消费端拿不到本地任何上下文，
        /// 只写一句「没播」既排不了障也证明不了「这是合法静默路径而不是异常吞掉」。
        /// 取值：noslot（越界）/ nosoul（没同步到 soulId）/ unbound（映射里缺口或未映射）/
        ///        notable（映射有键但动画表未登记或登记了空行）。
        /// </summary>
        public static string ExplainMissing(string soulId, int slot)
        {
            if (!IsCoveredSlot(slot)) return "noslot";
            if (string.IsNullOrEmpty(soulId)) return "nosoul";
            if (ResolveActionKey(soulId, slot).Length == 0) return "unbound";
            if (TriggersForSlot(soulId, slot).Length == 0) return "notable";
            return "";
        }
    }
}
