using System;

namespace DouluoDalu
{
    /// <summary>
    /// C 波 · S3 · C8（闪身步）**纯规则单源**：一次性受击免疫的键名/边界、闪烁方向解析、闪烁门（G4）判定。
    ///
    /// <para><b>为什么这些规则必须先在 Core 落地</b>：本片触碰的是防御链最热的
    /// <see cref="CombatPipeline"/>（每个受击帧都跑）与一段「会改本机 transform」的新运行时。
    /// 方向/边界/门序全部是零 Unity 依赖的算术，放 Core 才能被 xUnit 直测（宿主只剩「取真值 → 调本类」）；
    /// 若写在宿主里，就只能靠端内目检，而「闪烁方向错」「空中闪」恰恰是肉眼最难稳定复现的两类错。</para>
    ///
    /// <para><b>计数单源（规格 M3 裁决）</b>：本类**不持有任何次数**。「还能闪几次」永远等于账本
    /// <see cref="StatusStat.HitImmune"/> 条目的 <see cref="StatusEntry.Charges"/>（由 <c>attack_charges</c> 写），
    /// 层用尽 ⇒ 既不免疫也不闪（同一条件）。历史草案里的双计数器键（`blink_*` 族）**已删**，禁以任何形式复活
    /// （源码锁：全仓不得出现该字面量）。</para>
    ///
    /// <para><b>键族</b>：<c>blink_distance</c>（米，缺省 4）/ <c>blink_pierce</c>（0/1，缺省 1 = 可穿怪）。
    /// 两键只服务 <c>apply_buff:stat=hit_immune</c>（语法层硬拒其它写法，见
    /// <c>SkillParamRules.CheckPayloadExtensions</c>）。</para>
    /// </summary>
    public static class BlinkOnHitRules
    {
        /// <summary>
        /// 免伤层的线上属性名（`apply_buff:stat=hit_immune`）。
        /// 词表/标签/白名单/测试全部引用本常量，禁另写字面量（第二份就是漂移源）。
        /// </summary>
        public const string HitImmuneWireName = "hit_immune";

        /// <summary>闪烁距离键（米）。缺省 <see cref="DefaultBlinkDistanceMeters"/>。</summary>
        public const string BlinkDistanceKey = "blink_distance";

        /// <summary>闪烁穿怪键（0/1）。缺省 1 = 可穿怪（规格 G2），0 = 撞到角色即停（等同冲刺）。</summary>
        public const string BlinkPierceKey = "blink_pierce";

        /// <summary>闪烁距离缺省（米）：G2 的标称值（技能描述里的「后退 4 米」按此写）。</summary>
        public const float DefaultBlinkDistanceMeters = 4f;

        /// <summary>
        /// 闪烁距离下界（米）：0.3m 以下还不如原版的后仰位移，写出来只会让玩家觉得「技能没生效」。
        /// 与位移族的「太近 = 原地」口径（<c>SkillDisplacementRules.MinTravelDistanceMeters</c>）同量级。
        /// </summary>
        public const float MinBlinkDistanceMeters = 0.5f;

        /// <summary>
        /// 闪烁距离上界（米）：15m 已超过绝大多数战场的交战半径；再大就是「传送」而不是「闪身」，
        /// 且更容易被地形门截断成半程（观感 = 瞬移失败）。语法层用本值硬拒（不静默钳制）。
        /// </summary>
        public const float MaxBlinkDistanceMeters = 15f;

        /// <summary>
        /// 闪烁后的短无敌（秒）。取 0.15s：够盖住怪物的同一套连击第二段（原版攻击间隔典型 0.6~1.2s 的
        /// 后续帧与 AoE 二次结算），又短到不影响「连挨两下」的验证（规格 §8.6 端内：0.15s 内第二下不掉血）。
        /// </summary>
        public const float BlinkInvulnerableSeconds = 0.15f;

        /// <summary>
        /// 判定「有方向」的水平长度下限（米）：低于此值视为无数值意义（键盘输入是 0 或 1，
        /// 手柄摇杆真实推杆远大于本值）——只为吃掉浮点噪声，避免零输入时随机朝一个抖动的方向闪。
        /// </summary>
        public const float MinDirectionLength = 1e-3f;

        /// <summary>
        /// 生效距离（米）：未声明 ⇒ 缺省 4；脏值（NaN/≤0/±Inf）⇒ 回落缺省；越界 ⇒ 钳到
        /// [<see cref="MinBlinkDistanceMeters"/>, <see cref="MaxBlinkDistanceMeters"/>]。
        /// <para>语法层已用同一对常量硬拒越界写法，本函数只服务「手改账本 / 旧定义 / 编辑器直构」的兜底
        /// （与 <c>EffectiveShatterMul</c> / <c>EffectiveBlockStunSeconds</c> 同口径：判据单源、不静默改语义）。</para>
        /// </summary>
        public static float EffectiveDistance(bool hasDistance, float raw)
        {
            if (!hasDistance) return DefaultBlinkDistanceMeters;
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return DefaultBlinkDistanceMeters;
            if (raw <= 0f) return DefaultBlinkDistanceMeters;
            if (raw < MinBlinkDistanceMeters) return MinBlinkDistanceMeters;
            if (raw > MaxBlinkDistanceMeters) return MaxBlinkDistanceMeters;
            return raw;
        }

        /// <summary>
        /// 是否穿怪：未声明 ⇒ <c>true</c>（规格 G2「可穿怪、不可穿墙」是缺省行为）；
        /// 0/1 语义按「≥0.5 视为开」判（语法层已拒非 0/1 取值，此处只兜手改账本的脏值）。
        /// </summary>
        public static bool EffectivePierce(bool hasPierce, float raw)
        {
            if (!hasPierce) return true;
            if (float.IsNaN(raw)) return true;
            return raw >= 0.5f;
        }

        /// <summary>
        /// 闪烁方向（水平单位向量），优先级**定死**为：输入方向 → 攻击者反方向 → 视线反方向 → +Z 兜底。
        ///
        /// <para>逐条理由：</para>
        /// <list type="bullet">
        /// <item>**输入方向优先**（规格 G2 主句）：玩家按着方向键就是「我想往这边撤」，比自动判定更符合手感；
        ///   这也是 <c>distance_mode=input_direction</c> 位移早已用过的同一套输入源（<c>Character.GetMoveDir()</c>）。</item>
        /// <item>**无输入 ⇒ 朝攻击者反方向**（规格 m25 定稿）：离开伤害来源是唯一不需要玩家额外操作的直觉方向。</item>
        /// <item>**拿不到攻击者坐标 ⇒ 视线反方向**：怪贴脸/攻击者已销毁/地面 AoE（无攻击者）三种情况下都有确定行为，
        ///   绝不「原地闪」或「随机方向」（随机方向会把玩家甩进水里/悬崖，属 R2）。</item>
        /// <item>**全退化 ⇒ +Z**：与 <c>DdHorizontalAim.Flatten</c> 的兜底同向，纯为不产出零向量（零向量 = 原地不动）。</item>
        /// </list>
        ///
        /// <para>退化判据：任何入参含 NaN/±Inf，或水平长度 &lt; <see cref="MinDirectionLength"/>，都不参与选择。</para>
        /// </summary>
        /// <param name="inputDirection">当前移动输入（<c>Character.GetMoveDir()</c>，Y 分量忽略）。</param>
        /// <param name="playerPosition">玩家当前坐标（只用 XZ）。</param>
        /// <param name="hasAttacker">攻击者坐标是否可用（<c>hit.GetAttacker() != null</c>）。</param>
        /// <param name="attackerPosition">攻击者坐标（唯一用途：取「远离它」的方向）。</param>
        /// <param name="viewForward">玩家朝向（<c>transform.forward</c>，只用 XZ）。</param>
        public static DdVec3 ResolveDirection(
            DdVec3 inputDirection,
            DdVec3 playerPosition,
            bool hasAttacker,
            DdVec3 attackerPosition,
            DdVec3 viewForward)
        {
            DdVec3 fromInput = Flatten(inputDirection);
            if (IsUsable(fromInput)) return fromInput;

            if (hasAttacker)
            {
                var away = new DdVec3(
                    playerPosition.X - attackerPosition.X,
                    0f,
                    playerPosition.Z - attackerPosition.Z);
                DdVec3 fromAttacker = Flatten(away);
                if (IsUsable(fromAttacker)) return fromAttacker;
            }

            var backward = new DdVec3(-viewForward.X, 0f, -viewForward.Z);
            DdVec3 fromView = Flatten(backward);
            if (IsUsable(fromView)) return fromView;

            return new DdVec3(0f, 0f, 1f);
        }

        /// <summary>
        /// 闪烁门（规格 G4）：**只有站在干地上才闪**。空中（起跳/坠落/被击飞）、水里（游泳/深水漂浮）、
        /// 船上（甲板随浪起伏，直接写 transform 会被船体碰撞弹开）、骑乘（鞍座控制器接管位置）四种状态下
        /// 位移会被原版物理当场推翻 —— 结果是「目标点与落点不一致」，轻则抽搐重则卡进船体/坐骑。
        /// 这四种情况一律**只免疫不闪**（伤害照常归零），并记日志。
        /// </summary>
        /// <returns>可闪 ⇒ <c>null</c>；不可闪 ⇒ 中文原因（直接进日志）。</returns>
        public static string BlinkBlockReason(bool onGround, bool swimming, bool attachedToShip, bool riding)
        {
            // 顺序刻意如此：游泳时 IsOnGround() 恒 false，先判水才能给出「水里」而不是误导性的「空中」。
            if (swimming) return "水里";
            if (riding) return "骑乘";
            if (attachedToShip) return "船上";
            if (!onGround) return "空中";
            return null;
        }

        /// <summary>见 <see cref="BlinkBlockReason"/> 的布尔出口（判据仍单源那一处）。</summary>
        public static bool CanBlink(bool onGround, bool swimming, bool attachedToShip, bool riding)
        {
            return BlinkBlockReason(onGround, swimming, attachedToShip, riding) == null;
        }

        /// <summary>拍平到 XZ 并归一（零/退化 ⇒ 零向量；绝不产出 NaN）。</summary>
        private static DdVec3 Flatten(DdVec3 v)
        {
            if (float.IsNaN(v.X) || float.IsNaN(v.Z) || float.IsInfinity(v.X) || float.IsInfinity(v.Z))
            {
                return DdVec3.Zero;
            }
            return new DdVec3(v.X, 0f, v.Z).NormalizedHorizontal();
        }

        private static bool IsUsable(DdVec3 v)
        {
            return !v.IsZero && v.LengthHorizontal >= MinDirectionLength;
        }
    }
}
