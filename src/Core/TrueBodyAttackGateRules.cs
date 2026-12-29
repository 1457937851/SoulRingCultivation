namespace DouluoDalu
{
    // ============================================================================================
    // T5-pre（真身左键出伤）：真身期 `Humanoid.StartAttack` 的放行判据（**唯一真源**，纯 Core 零 Unity）。
    //
    // 要解决的问题（本单坐实的 P0 死链，逐环可复核）：
    //   ① `src/SkillSystem.cs` 的 `PatchSoulAttackGate.Prefix` 在真身接管期把 `Humanoid.StartAttack`
    //      整段 `return false`（M5-03 S2「禁武器操作」）；
    //   ② 22 兽 + 8 Boss 里有 30 条** empower / swing_launch 型**怪物技绑定（13 只左键 + 11 只右键 + 6 只槽技），
    //      这两种 delivery 的施放语义是「上窗口、不打伤害」（`SkillPrimitiveRunner.cs` 的 `case Empower` /
    //      `case SwingLaunch` 明写**绝不调 ExecutePayloads**）；
    //   ③ 它们唯一的载荷消费点是**真实命中**：empower 走 `CombatPatches.PatchCombatEmpowerHit`
    //      （`Character.Damage` Postfix）、swing_launch 走 `SkillSwingLaunchPatches`（`Attack.Stop` Postfix）；
    //   ④ 而 `Character.Damage` / `Attack.Stop` 都要求「先有一次真实攻击」——原版唯一的 Attack 实例工厂
    //      就是 `Humanoid.StartAttack`（反编译 Humanoid.cs:280-317：`m_currentAttack = attack` 只在这里赋值；
    //      `Attack.DoMeleeAttack` 是 private、只由 `Attack.OnAttackTrigger` 调）⇒ 被第 ① 步拦死。
    //   ⇒ 这 30 条绑定的真身按键**永远打不出伤害**（左键 13 只是最显眼的一批）。
    //
    // 为什么修法在「门」而不在别处（禁走的两条岔路，留档防复辟）：
    //   · 在 `TrueBodyInput` 里反射补一次攻击 = 复制原版 `Humanoid.StartAttack` 的检查/队列/地面检测，
    //     且 Harmony 已把方法体改写成 detour，没有「绕过 patch 调原实现」的干净入口 ⇒ 高危。
    //   · 把 empower 载荷改成施放即打一发 = 改 empower 语义（`window_count=4` 的「接下来 4 次命中携带」
    //     退化成「每按一次打一发」），并会与器武魂同一条 empower 规则分叉 ⇒ 语义破坏。
    //
    // 本判据的三态（宿主只消费、不重写）：
    //   · PassThrough        —— 不在真身接管期：交回 `PatchSoulAttackGate` 原有武魂门，逐字节旧行为；
    //   · AllowUnarmedHit    —— 真身接管期 ∧ 本键怪物技「等一次真实命中」∧ 手持件就是**原版徒手件**：
    //                           放行这一次攻击（拳/爪），让武器命中真的发生 ⇒ 载荷有了消费点；
    //   · Block              —— 其余全部照旧拦（含「手持真武器/工具」：M5-03 S2 禁武器操作不变）。
    //
    // 「持徒手件」的判据归宿主（引用比较，口径见 `CombatPatches.IsWieldingNonUnarmedWeapon`：
    // `GetCurrentWeapon()` 与原版 `m_unarmedWeapon.m_itemData` 同一实例 = 空手；爪击只替换
    // `m_itemData.m_shared`、实例不变 ⇒ 爪态仍判徒手），本类只吃这个布尔事实，不碰 Unity。
    // ============================================================================================

    /// <summary>真身期攻击门的三种出口（宿主 `PatchSoulAttackGate.Prefix` 唯一消费）。</summary>
    public enum TrueBodyAttackGate
    {
        /// <summary>不在真身接管期：不表态，继续走原有武魂门（旧行为不变）。</summary>
        PassThrough = 0,

        /// <summary>真身接管期 + 本魂有「等真实命中」的怪物技绑定 + 手持原版徒手件：放行这一次真实攻击。</summary>
        AllowUnarmedHit = 1,

        /// <summary>真身接管期但条件不成立：拦（禁武器操作原样保留）。</summary>
        Block = 2
    }

    /// <summary>
    /// 真身期 <c>Humanoid.StartAttack</c> 放行判据（纯函数；宿主与 xUnit 共用同一份，禁第二份判据）。
    /// </summary>
    public static class TrueBodyAttackGateRules
    {
        /// <summary>
        /// 三态判定。入参全部是**调用点已有的事实**（无查表、无时钟、无副作用）：
        /// <paramref name="trueBodyInputActive"/> = `TrueBodyInput.IsActive`（真身窗口 ∧ 本魂有怪物技映射 ⇒
        /// 器/辅助恒 false，它们根本走不到本分支）；
        /// <paramref name="soulNeedsRealHit"/> = **这个魂**的怪物技绑定里至少有一条
        /// <see cref="DeliveryWaitsForRealHit"/>（当前 22 兽里的 21 只；B16 全是 instant ⇒ 恒 false，完全不受本例外影响）；
        /// <paramref name="holdsVanillaUnarmed"/> = 手持件是不是原版徒手件（引用比较，见类头注释）。
        /// <para><b>为什么判据的域是「魂」而不是「这一次按的是哪一键」</b>：窗口由左键/右键/槽技**任一**按键武装，
        /// 但消费只发生在「之后的真实命中」上 —— 例如 B26 灰烬之鹫的唯一 empower 绑在**槽 2**（B26_A01a），
        /// 它的左/右键都是 instant。若按「本键是不是 empower」判，槽 2 开的窗口永远等不到命中（同样零伤害），
        /// 本单的缺口就只修了一半。按魂判则「这个魂需不需要真实命中通道」一个事实就从根上讲完了。
        /// <b>代价是全量的，不止 B26</b>：按魂判 = 这 21 只兽的**所有按键**都拿到徒手例外，于是它们的
        /// instant 左/右键也会真的起手一拳（技能照常即时结算 + 原版拳真的打出去 = 双份输出、双份耐力开销、
        /// 「命中触发」类被动多一次）。按随包内置库实读：21 只里 17 只的左/右键含 instant 键
        /// （16 只单边 + B26 双边，共 18 个键；只有 B03/B06/B07/B25 左右键双 empower 无外溢；
        /// B16 左右均 instant 且无 empower 槽 ⇒ 判据恒 false，不受本例外影响）。
        /// 仍选按魂判的理由：B26 唯一的 empower 在槽 2，按键判则槽 2 武装的窗口永远等不到命中（本单只修一半）；
        /// 而外溢那 18 个键只是多一拳物理输出，不改变任何技能语义（instant 本来就即时结算，从不靠命中）。</para>
        /// </summary>
        public static TrueBodyAttackGate Decide(bool trueBodyInputActive, bool soulNeedsRealHit,
            bool holdsVanillaUnarmed)
        {
            if (!trueBodyInputActive) return TrueBodyAttackGate.PassThrough;
            if (!soulNeedsRealHit) return TrueBodyAttackGate.Block;
            return holdsVanillaUnarmed ? TrueBodyAttackGate.AllowUnarmedHit : TrueBodyAttackGate.Block;
        }

        /// <summary>
        /// 该 delivery 的载荷是否**只能由一次真实攻击**携带（= 施放只上窗口、不打伤害）：
        /// · <see cref="SkillDelivery.Empower"/>：消费点 = `Character.Damage` Postfix（`PatchCombatEmpowerHit`）；
        /// · （原 `SkillDelivery.SwingLaunch` 一支已随 R3b-2b 真删，本判据只剩 empower。）
        /// 两者同型（施放语义都是「上状态」），故共用同一条判据；其余 delivery 施放时就自己投送载荷，
        /// 不依赖真实命中 ⇒ 恒 false（真身期照旧拦，禁武器操作不受影响）。
        /// 今日兽/Boss 绑定里没有 swing_launch（只有 30 条 empower），这一支是防「以后改绑成挥砍释放就静默变死」。
        /// </summary>
        public static bool DeliveryWaitsForRealHit(SkillDelivery kind)
        {
            return kind == SkillDelivery.Empower;
        }

        /// <summary>
        /// 三态的 wire 名（仅用于**只读探针/日志**回显；禁当成数据格式写进四表/定义库）：
        /// <c>pass</c> / <c>allow_unarmed</c> / <c>block</c>。端内验真身左键修复时，探针读这一列即可
        /// 分辨「门没接线」与「门结构对但事实不对」（前者恒 pass/block，后者会随徒手/持械翻转）。
        /// </summary>
        public static string ToWire(TrueBodyAttackGate gate)
        {
            switch (gate)
            {
                case TrueBodyAttackGate.AllowUnarmedHit: return "allow_unarmed";
                case TrueBodyAttackGate.Block: return "block";
                default: return "pass";
            }
        }
    }
}
