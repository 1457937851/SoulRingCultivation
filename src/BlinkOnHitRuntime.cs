using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// C 波 · S3 · C8（闪身步）**受击闪烁运行时**：免伤层被核销的那一刻，朝输入方向闪一段距离。
    ///
    /// <para><b>它不管伤害</b>：伤害归零与层数核销全在 <see cref="CombatPipeline.ApplyDefenseMitigationBeforeShield"/>
    /// 的步骤 0.5（唯一消费点）。本类只回答两件事：「这层带不带闪烁规格」「往哪闪、闪多远、闪过去算不算站得住」。</para>
    ///
    /// <para><b>计数单源（规格 M3）</b>：Profile **只存 distance / pierce / 到期时刻**，没有次数字段 ——
    /// 还能闪几次永远等于账本 <see cref="StatusStat.HitImmune"/> 条目的 Charges。层用尽 ⇒ 管道不会核销 ⇒
    /// 调用方根本不会走到这里（既不免疫也不闪，同一条件）。</para>
    ///
    /// <para><b>零新 RPC / 零新 ZDO</b>（规格 §8.4）：闪烁只写本机 transform，远端看到插值跳位，
    /// 与既有位移技（dash/charge）同观感；0.15s 无敌复用既有 <see cref="TraversalRuntime.SetTravelInvulnerable"/>
    /// （它已同时被 <c>PatchCombatVictimDefense</c> 与 <c>PatchCombatApplyDamage</c> 两个入口读）。</para>
    ///
    /// <para><b>位移为什么用扫掠循环而不是 <c>ResolveSafeGroundedDestination</c></b>（规格 §8.3-2 名义链的偏差，
    /// 已记入施工报告 §偏差）：该函数**完全不看角色层**（solidMask 只有 terrain/static_solid/piece/Default_small），
    /// 因此无法表达 <c>blink_pierce=0</c>（撞到角色即停）——写上去就是「键在、没人读」的静默无效键。
    /// 规格 §8.3-3 又要求「禁复制扫掠函数（单源）」并把穿怪标志装在 <c>SkillDashSweep.TryAdvanceStep</c> 上，
    /// 所以这里复用那条扫掠（逐步循环 = 冲撞/位移解算的同一条既有范式），
    /// 语义 = 逐段胶囊扫掠（墙/地形必停）+ 角色层按 pierce 决定跳不跳 + 每步贴地/水面/跨域门。
    /// <c>blink_pierce=1</c> 时与 <c>ResolveSafeGroundedDestination</c> 的角色行为一致，且多了「墙体扫掠」（更严）。</para>
    /// </summary>
    public static class BlinkOnHitRuntime
    {
        /// <summary>一次闪烁的规格（**无次数**，见类注释 M3 单源）。</summary>
        private sealed class Profile
        {
            public float DistanceMeters;
            public bool PierceMonsters;
            public float ExpireAt;
        }

        // 每 SoulState 单槽：新施覆盖旧（规格 m19 的同族口径——不做「多条并存/跳过」那种第二套规则）。
        // 弱键 ⇒ 玩家对象销毁即自动可回收；退世界另有 ClearAll 确定性清场。
        private static readonly ConditionalWeakTable<SoulState, Profile> s_profiles =
            new ConditionalWeakTable<SoulState, Profile>();

        /// <summary>
        /// 登记/覆盖本 soul 的闪烁规格（由 <c>SkillPayloadExecutor.ExecuteApplyBuff</c> 在
        /// <c>stat=hit_immune</c> 真正落账之后调用）。
        /// </summary>
        /// <param name="durationSeconds">与免伤层条目同一个存续（开关技 = +∞）；≤0 视为永久。</param>
        public static void Register(Player player, SoulState soul, string sourceKey, BlinkParams blink, float durationSeconds, float now)
        {
            if (player == null || soul == null) return;
            if (blink == null) blink = BlinkParams.Default;

            var profile = new Profile
            {
                DistanceMeters = blink.EffectiveDistance,
                PierceMonsters = blink.EffectivePierce,
                ExpireAt = durationSeconds > 0f && !float.IsInfinity(durationSeconds)
                    ? now + durationSeconds
                    : float.PositiveInfinity
            };
            // ConditionalWeakTable 没有索引器：Remove + Add 才是「覆盖」的确定写法
            //（Add 对已存在的键会抛 ArgumentException，不能只写 Add）。
            s_profiles.Remove(soul);
            s_profiles.Add(soul, profile);
        }

        /// <summary>
        /// 免伤层被核销后调用：若本次该闪且站得住，就把本体挪过去并给 0.15s 短无敌。
        /// 调用方（<c>CombatPatches.PatchCombatVictimDefense</c>）已保证：本次伤害真的被免伤层归零了。
        /// </summary>
        /// <returns>真的闪了 ⇒ true（端内回归/日志用）。</returns>
        public static bool TryBlink(Player player, SoulState soul, Character attacker, float now)
        {
            if (player == null || soul == null) return false;

            Profile profile;
            if (!s_profiles.TryGetValue(soul, out profile) || profile == null) return false;
            // 规格条目到期（免伤层通常同时到期/用尽）⇒ 不再闪。双保险：真正的判据仍是无层不核销。
            if (now > profile.ExpireAt) return false;

            // G4：空中 / 水里 / 船上 / 骑乘 —— 只免疫，不位移（写 transform 会被原版物理当场推翻）。
            string blocked = BlinkOnHitRules.BlinkBlockReason(
                player.IsOnGround(), player.IsSwimming(), player.IsAttachedToShip(), player.IsRiding());
            if (blocked != null)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[Blink] 受击闪烁跳过（" + blocked + "）：本次只免疫伤害，不位移");
                }
                return false;
            }

            // 试放抑制态不动本体（与所有写本体状态的运行时同一条纪律：27g / 规格 §0.3-5）。
            if (!ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(player))) return false;

            Vector3 start = player.transform.position;
            Vector3 input = player.GetMoveDir();
            Vector3 forward = player.transform.forward;
            Vector3 attackerPos = attacker != null ? attacker.transform.position : Vector3.zero;

            DdVec3 dirCore = BlinkOnHitRules.ResolveDirection(
                new DdVec3(input.x, 0f, input.z),
                new DdVec3(start.x, 0f, start.z),
                attacker != null,
                new DdVec3(attackerPos.x, 0f, attackerPos.z),
                new DdVec3(forward.x, 0f, forward.z));
            Vector3 dir = new Vector3(dirCore.X, 0f, dirCore.Z);

            Vector3 end = Sweep(player, start, dir, profile.DistanceMeters, profile.PierceMonsters);
            float moved = new Vector2(end.x - start.x, end.z - start.z).magnitude;

            SkillDashSweep.MoveCharacterSafely(player, end);
            // 换高度出现必须把摔伤基准一起搬过去（否则「从坡上往下闪」按旧高度结算摔伤 —— 原版
            // Player.UpdateTeleport 落地第一件事就是钉基准，本类走同一个共享实现）。
            CharacterAirAltitude.PinToCurrentHeight(player);
            // G2：闪烁期间 0.15s 无敌。与位移同帧写，第二段伤害在下一次受击入口就被既有门吃掉。
            TraversalRuntime.SetTravelInvulnerable(player, BlinkOnHitRules.BlinkInvulnerableSeconds);

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Blink] 闪身步 " + moved.ToString("0.##")
                    + "m 向 " + dir.ToString("0.##") + (profile.PierceMonsters ? "（穿怪）" : "（不穿怪）"));
            }
            return true;
        }

        /// <summary>
        /// 逐段扫掠到「站得住」的最远点：每步都走 <see cref="SkillDashSweep.TryAdvanceStep"/>
        /// （墙/地形必停、贴地/水面/跨域门齐全），角色层按 <paramref name="pierceMonsters"/> 决定跳过。
        /// **禁另写一份扫掠**（规格 §8.3-3）：本方法是全仓唯一给 <c>passThroughMonsters:true</c> 的调用点。
        /// </summary>
        private static Vector3 Sweep(Player player, Vector3 start, Vector3 dir, float distance, bool pierceMonsters)
        {
            if (distance <= 0f) return start;
            Vector3 cur = start;
            int steps = SkillDashPhysicsRules.ComputeStepCount(distance);
            float stepSize = distance / Mathf.Max(1, steps);
            for (int i = 0; i < steps; i++)
            {
                SkillDashSweep.StepOutcome step = SkillDashSweep.TryAdvanceStep(player, cur, dir, stepSize, pierceMonsters);
                cur = step.EndPosition;
                if (step.Blocked) break;
            }
            return cur;
        }

        /// <summary>退世界/重生清场（与其它运行时同一条清理链，防跨档泄漏一份旧规格）。</summary>
        public static void ClearAll()
        {
            s_profiles.Clear();
        }
    }
}
