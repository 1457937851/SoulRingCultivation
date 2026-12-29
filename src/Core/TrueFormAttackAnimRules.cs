using System;

namespace DouluoDalu
{
    // 缺陷 2（联机视觉）：武魂真身「真身攻击模板」路径（P2，22 只兽用怪物原版招）的远端施法动作同步纯判定单源。
    //
    // 病灶：TrueBodyInput.CastTemplateAttack → BeastAttackRuntime.TryExecute 全程没有任何联机广播 ⇒
    // 队友那边只看到施法者站着不动。既有 C2 通道（DdSkillCastVisual + 槽位 → TrueFormCastAnimRules 静态表）
    // 只登记了 8 只 Boss 的槽 1-6（且不含左/右键），而模板招的动画名是运行时从怪物 prefab 招池取的
    // （还可能是随机变体）⇒ 远端无法由 slot 反推 ⇒ 只能把本次实际播放的动画名直接发给远端。
    //
    // 本文件只做**纯判定**（零 Unity / BepInEx 依赖，可离线单测），两个问题各一个出口：
    //   ① 动画名合法性：<see cref="IsValidAnimName"/> —— 发送端与接收端**共用同一判据**；
    //      接收端必须再校验一次：网线上来的字符串不可信，空串/超长/带怪字符的串绝不直接喂给 Animator。
    //   ② 发送守卫：<see cref="ShouldSend"/>（动画名合法 ∧ 本地玩家 ∧ 联机有 peer ∧ ZDOID 有效）。
    //
    // 红线：零新 ZDO 键、零 Ex 包、不改 SendTrueBodyCastVisual 语义 —— 仅新增一条专用 RPC
    //（载荷 <ZDOID, string>：施法者 + 本次实际播放的 trigger 名）。
    public static class TrueFormAttackAnimRules
    {
        /// <summary>
        /// 动画 trigger 名长度上限。原版攻击动画名（如 attack_chain_slamL_double）都在 64 以内；
        /// 超长串一律判非法（接收端防对端喂任意长串进 Animator）。
        /// </summary>
        public const int MaxAnimNameLength = 64;

        /// <summary>
        /// 动画 trigger 名字符集/长度白名单：非空、≤ <see cref="MaxAnimNameLength"/>、只含字母/数字/下划线。
        /// 依据：TrueFormCastAnimRules 表里的 trigger 与原版 Attack.cs 的 m_attackAnimation 约定
        /// （attack_claw_left / attack_slash1 / attack_chain_slamL_double）都只由这三类字符构成；
        /// 其余字符（空格、路径分隔符、引号等）没有任何合法 trigger 会用到，一律当非法输入拒绝。
        /// </summary>
        public static bool IsValidAnimName(string anim)
        {
            if (string.IsNullOrEmpty(anim)) return false;
            if (anim.Length > MaxAnimNameLength) return false;
            for (int i = 0; i < anim.Length; i++)
            {
                char c = anim[i];
                bool ok = (c >= 'a' && c <= 'z')
                          || (c >= 'A' && c <= 'Z')
                          || (c >= '0' && c <= '9')
                          || c == '_';
                if (!ok) return false;
            }
            return true;
        }

        /// <summary>
        /// 发送守卫：四条全真才发。宿主把 ZNet 事实（是否本地玩家 / 有没有 peer / ZDOID 是否有效）
        /// 以布尔喂进来，本文件保持零 Unity 依赖；顺序按「最便宜的判定优先」。
        /// 形态与 <see cref="TrueBodyCastVisualRules.ShouldSend"/> 同构（那条只管槽 1-6，本条的动画名已自带身份）。
        /// </summary>
        public static bool ShouldSend(string anim, bool isLocalPlayer, bool hasPeers, bool hasValidZdoId)
        {
            if (!IsValidAnimName(anim)) return false;
            if (!isLocalPlayer) return false;
            if (!hasPeers) return false;   // 单机零包（与既有一切联机广播同口径）
            return hasValidZdoId;
        }
    }
}
