using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // M4 工单 03（武魂真身动画驱动）核心纯逻辑：零 UnityEngine 依赖，可在 Core（netstandard2.1）与 xUnit 中直接使用。
    // 所有判定均以原版真实规则为准：
    //  - LocomotionGain：玩家与克隆生物 m_runSpeed（Character 公开字段，probe 已核实）的比值增益；
    //  - BuildAttackTriggerCandidates：还原 Attack.Start 的 trigger 拼接规则（probe 反编译 IL 核实）；
    //  - MatchesAttackTag：还原 Player.InAttack 的过渡期语义（过渡期取 next 状态 tagHash，否则取 current）。
    public static class BeastAnimRules
    {
        // 克隆体与源玩家共有的 locomotion float 参数名（原版人类/生物 Animator 控制器的标准参数）
        // 注：turn_speed 是死项——原版玩家控制器没有该参数（基线 dev/baselines/anim_triggers_baseline.json
        // 实证 150 个参数里无 turn_speed），镜像筛选 `HasParameter(_srcAnim, h)` 天然把它挡掉，永远不进 _floatHashes。
        // 刻意保留：生物控制器普遍有 turn_speed，若将来玩家控制器补上它即自动生效（删除无收益，反丢一条兼容位）。
        public static readonly string[] LocomotionFloats = { "forward_speed", "sideway_speed", "turn_speed" };

        // 克隆体与源玩家共有的 locomotion bool 参数名（原版控制器标准参数）
        // flying 已于 M8 飞行动画片摘出本白名单：镜像路径要求「克隆体有 ∧ 源玩家有」同名参数，而原版玩家控制器
        // 没有 flying（基线 dev/baselines/anim_triggers_baseline.json 实证）⇒ 镜像恒失效、克隆体 flying 恒 false
        // （真身飞行时状态机留在地面 Movement_Ground，把 6/13/24 m/s 当跑步速度播走路循环）。
        // 现改由 DdTrueFormAnimDriver 专用通道直写（见下方 FlyingParamName 等三个常量）；摘出是为了防两处各写。
        public static readonly string[] LocomotionBools = { "onGround", "inWater", "encumbered", "blocking" };

        // M8 飞行动画片：真身克隆体飞行演出三参数名（单源，宿主 src/BeastTrueFormAnim.cs 只从这里取名）。
        //  - FlyingParamName：克隆体 flying 布尔——由驱动直写源玩家 Character.m_flying（public 字段）的值，
        //    绕过镜像路径（源玩家控制器无此参数，见 LocomotionBools 注释）；
        //  - FlyTakeoffTriggerName / FlyLandTriggerName：起飞/落地边沿 trigger——源玩家 m_flying 上升沿打前者、
        //    下降沿打后者（降落态 Descending 已写 m_flying=false ⇒ 自动切回走路）。
        // 三个名字均「运行时发现」：克隆体 Animator 没有对应参数（且类型不符）时整段跳过、零写入，绝不静默写坏。
        public const string FlyingParamName = "flying";
        public const string FlyTakeoffTriggerName = "fly_takeoff";
        public const string FlyLandTriggerName = "fly_land";

        // 移动增益钳制：原型阶段放宽到 [0.5, 3.0]，避免极端体型生物（巨魔/巨人）步态过慢或过快。
        public const float GainMin = 0.5f;
        public const float GainMax = 3.0f;

        // 计算「玩家跑速 / 克隆生物跑速」的步态增益并钳制 [0.5, 3.0]。
        // 任一参数为 NaN/Infinity、玩家跑速 <= 0、或克隆跑速 <= 0.01（分母无意义）时返回 1f 兜底。
        public static float LocomotionGain(float playerRunSpeed, float prefabRunSpeed)
        {
            if (float.IsNaN(playerRunSpeed) || float.IsInfinity(playerRunSpeed)) return 1f;
            if (float.IsNaN(prefabRunSpeed) || float.IsInfinity(prefabRunSpeed)) return 1f;
            if (playerRunSpeed <= 0f || prefabRunSpeed <= 0.01f) return 1f;

            float gain = playerRunSpeed / prefabRunSpeed;
            if (float.IsNaN(gain) || float.IsInfinity(gain)) return 1f;
            return Math.Clamp(gain, GainMin, GainMax);
        }

        // 攻击触发上升沿判定（与「每次攻击只触发一次 trigger」的真实语义一致）。
        public static bool ShouldFireAttack(bool wasAttacking, bool isAttacking)
        {
            return !wasAttacking && isAttacking;
        }

        // A01（联机飞行镜像）：克隆体本帧 flying 布尔的唯一裁决。
        //  - 本地源（Host/客机自己的克隆体）：仍直读源玩家 Character.m_flying（本地真值，不走镜像，
        //    防镜像态与自己重复驱动）；
        //  - 远端源：已收到 dd_vis_fly 镜像态（hasRemoteState）就以镜像态为准；尚未收到则回落原值
        //    （远端 Source.m_flying 恒 false，与改前一致）。
        public static bool ResolveFlying(bool isLocalSource, bool sourceFlying, bool hasRemoteState, bool remoteFlying)
        {
            if (isLocalSource) return sourceFlying;
            if (hasRemoteState) return remoteFlying;
            return sourceFlying;
        }

        // 按 Attack.Start 真实规则生成攻击 trigger 候选名数组：
        //  1) chainLevels > 1 时优先 name+"0"..name+(chainLevels-1)（连段）；
        //  2) randomAnims > 0 时追加 name+"0"..name+(randomAnims-1)（随机变体）；
        //  3) 追加基础 name（若非空）；
        //  4) 最后兜底附加 "attack" / "attack0" / "attack1"（绝大多数原版控制器的攻击 trigger）。
        // 全程保序去重、跳过空串；attackAnim 为空时只产出兜底三个。
        public static string[] BuildAttackTriggerCandidates(string attackAnim, int chainLevels, int randomAnims)
        {
            var list = new List<string>();
            bool hasName = !string.IsNullOrEmpty(attackAnim);

            if (hasName)
            {
                if (chainLevels > 1)
                {
                    int n = chainLevels;
                    if (n > 16) n = 16; // 防御：连段数异常大时封顶，避免无意义内存占用
                    for (int i = 0; i < n; i++) AddUnique(list, attackAnim + i.ToString());
                }
                if (randomAnims > 0)
                {
                    int n = randomAnims;
                    if (n > 16) n = 16;
                    for (int i = 0; i < n; i++) AddUnique(list, attackAnim + i.ToString());
                }
                AddUnique(list, attackAnim);
            }

            AddUnique(list, "attack");
            AddUnique(list, "attack0");
            AddUnique(list, "attack1");
            return list.ToArray();
        }

        // 攻击 trigger 兜底合并（M4 工单 03 切片 2，修复 Dragon 等物种 attack=0）：
        //  1) 第一阶段：explicitCandidates（武器配置生成）中真实存在于 animatorTriggerNames 的触发器，保序保留——
        //     仅剔除 IsExcludedAttackTriggerName 命中的非攻击招式（attack_taunt/taunt），其余名字（含
        //     swing_longsword0 / attack1 / attack_bite / attack_claw_left / punch / throw / attack_stomp /
        //     attack_flegs 等武器自带自定义攻击 trigger）一律保留；
        //  2) 第二阶段：animatorTriggerNames 中「攻击前缀/经典近战词」的真实触发器兜底追加（保序去重）——
        //     以 "attack" 开头（排除 attack_taunt 这类非攻击动作），或以 "punch"/"swing_logv"/"swing_logh"/"throw" 开头。
        //  确保 Dragon（attack_bite/attack_claw_left/attack_claw_right/attack_iceball/attack_breath）与
        //  Troll（attack/punch/swing_logv/…）等任意物种都不会 attack=0。
        public static string[] MergeTriggerCandidates(IEnumerable<string> explicitCandidates, IEnumerable<string> animatorTriggerNames)
        {
            var result = new List<string>();
            var animSet = new HashSet<string>(StringComparer.Ordinal);
            var animOrder = new List<string>();
            if (animatorTriggerNames != null)
            {
                foreach (var n in animatorTriggerNames)
                {
                    if (string.IsNullOrEmpty(n) || animSet.Contains(n)) continue;
                    animSet.Add(n);
                    animOrder.Add(n);
                }
            }
            if (explicitCandidates != null)
            {
                foreach (var c in explicitCandidates)
                {
                    if (string.IsNullOrEmpty(c) || !animSet.Contains(c)) continue;
                    if (IsExcludedAttackTriggerName(c)) continue; // 第 1 阶段同样剔除嘲讽等非攻击招式（Spec 审察打回修复）
                    AddUnique(result, c);
                }
            }
            for (int i = 0; i < animOrder.Count; i++)
            {
                if (IsMeleeAttackTriggerName(animOrder[i])) AddUnique(result, animOrder[i]);
            }
            return result.ToArray();
        }

        // 攻击 trigger 显式排除名单：这些名字虽可能出现在武器/生物配置里，但不是攻击招式。
        // 只精确排除嘲讽类动作，绝不误杀 swing_longsword0 / attack_stomp / attack_flegs 等合法自定义攻击名。
        public static bool IsExcludedAttackTriggerName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return string.Equals(name, "attack_taunt", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "taunt", StringComparison.OrdinalIgnoreCase);
        }

        // 近战攻击 trigger 名判定：以 "attack" 开头（排除嘲讽等非攻击动作），或经典近战词前缀。
        public static bool IsMeleeAttackTriggerName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name.StartsWith("attack", StringComparison.Ordinal))
            {
                return !IsExcludedAttackTriggerName(name); // 嘲讽不是攻击招式（M4 工单 03 切片 2 实机核实）
            }
            return name.StartsWith("punch", StringComparison.Ordinal)
                || name.StartsWith("swing_logv", StringComparison.Ordinal)
                || name.StartsWith("swing_logh", StringComparison.Ordinal)
                || name.StartsWith("throw", StringComparison.Ordinal);
        }

        // M7-08 pose 目录扩充：表现语义（非攻击）trigger 名判定——吼叫/跳跃/情绪/受击/唤醒等真实关键词族。
        // 禁猜名：只按关键词族做大小写不敏感子串匹配，过滤「运行时真实枚举」的 trigger 名
        // （命中才保留，未命中自然不出现），绝不硬编码任何不存在于原版 Animator 的完整 trigger 名。
        // 关键词出处（施工核实）：
        //   - jump / wakeup / stagger / taunt：S08 克隆体端内 probe 实证的非攻击 trigger 名族。
        //     出处随对象更换更新：m16 起 S08 = FrozenKing_p3，实测 18 个 Trigger 里非攻击的是
        //     jump / wakeup / stagger / attack_taunt（`frozenking-forensics.md` §gap-2）；旧 JotunWarrior
        //     的 14 个名单已随对象退役。关键词族本身按「有没有这个词根」匹配，对这四种名都成立。
        //   - roar / howl / emote：尘 2026-11-27 拍板点名的表现语义族（emote_* 为玩家情绪 trigger 前缀，
        //     roar/howl 沿用兽叫语义）；
        //   - growl / bark / cry / call / alert / grunt：沿用已核实的音频吼叫关键词族
        //     （PhantomRules.s_roarKeywords），对应怪物发声/警戒类 trigger（如狼 howl/growl、Boss roar）。
        private static readonly string[] s_expressionKeywords =
        {
            "roar", "howl", "jump", "emote", "wakeup", "stagger", "taunt",
            "growl", "bark", "cry", "call", "alert", "grunt"
        };

        public static bool IsExpressionTriggerName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            for (int i = 0; i < s_expressionKeywords.Length; i++)
            {
                if (name.IndexOf(s_expressionKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        // trigger 名三分类（pose 目录过滤 + 面板分组共用单真源）。
        // 优先级：Attack 先于 Expression（如 attack_roar 归攻击），其余（idle/walk/death/equip 等
        // 既非攻击也非表现的参数）归 None，不入 pose 目录。
        public enum TriggerKind { None, Attack, Expression }

        public static TriggerKind ClassifyTriggerKind(string name)
        {
            if (string.IsNullOrEmpty(name)) return TriggerKind.None;
            if (IsMeleeAttackTriggerName(name)) return TriggerKind.Attack;
            if (IsExpressionTriggerName(name)) return TriggerKind.Expression;
            return TriggerKind.None;
        }

        private static void AddUnique(List<string> list, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            if (list.Contains(value)) return;
            list.Add(value);
        }

        // NaN/Infinity 回退到 fallback，其余原样返回。
        public static float SanitizeFinite(float v, float fallback)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return fallback;
            return v;
        }

        // 还原 Player.InAttack 的逐层判定语义（probe IL 核实）：
        //  处于过渡期时与「下一状态」tagHash 比较，否则与「当前状态」tagHash 比较。
        public static bool MatchesAttackTag(int currentTagHash, int nextTagHash, bool inTransition, int attackTagHash)
        {
            return (inTransition ? nextTagHash : currentTagHash) == attackTagHash;
        }
    }
}
