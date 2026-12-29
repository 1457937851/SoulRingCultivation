using System;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 数据驱动引导投送组件（`channel_hold`）：
    /// 衔接 Core <see cref="SkillChannelStateMachine"/> + <see cref="ChannelInputRules"/> +
    /// <see cref="SkillChannelRoot"/> / <see cref="PatchCombatTakeInput"/>。
    /// 支持配置驱动 `LockMove` 移动锁定、严格 `0.4s` 防误触窗口、过窗再按提前结算、
    /// 以及右键 / Esc / 翻滚主动取消。（引导脉冲倍率恒 1.0：反比缩放已随片 4c-1 整条退役，见
    /// <see cref="SkillDamageScaling.ChannelTargetScale"/>。）
    /// </summary>
    public sealed class DdPrimitiveChannel : DdChannelBase
    {
        private readonly SkillChannelStateMachine _sm = new SkillChannelStateMachine();
        private SkillExecutionContext _ctx;
        private bool _firstPulse = true;

        /// <summary>
        /// D22/F10：蓄力齐放（`delivery_params.charge_release="1"`）的已蓄把数账本。
        /// 累计 / 上限 / 松手发数 / 视觉剑数全部走 Core 单源 <see cref="SkillChargeReleaseRules"/>。
        /// 非蓄力行本字段恒 0（旧行为逐位不变）。
        /// </summary>
        private int _pendingShots;

        /// <summary>
        /// 模块组装化批 B3：通用环绕视觉（纯表现；`guide_orbit=1` 的引导×投射物行才有）。
        /// 判据单源 = <see cref="SkillOrbitVisualRules.IsEnabled"/>，本类不自拼条件。
        /// null = 本行不要环绕（legacy 引导 / 无 guide_orbit / 非投射物载体）。
        /// </summary>
        private DdOrbitVisual _orbit;

        protected override float? CooldownOverrideSeconds
        {
            get { return _ctx != null && _ctx.Plan != null ? (float?)_ctx.Plan.Cd : null; }
        }

        public SkillChannelStateMachine StateMachine { get { return _sm; } }

        /// <summary>
        /// G4：真实范围几何 = 施放 ctx 的 `Plan.Targeting` + `RadiusMultiplier`（尺寸已含 mul）。
        /// `_ctx` 在生产路径**存活**（InitFromPlan 持有，与 `_v2Ctx` 那种被 Init() 清掉的死读陷阱不同），
        /// 因此每帧现算即可；无 ctx（理论上不可达）⇒ 基类 IsValid=false 不画。
        /// （斧刃风暴：enemy_circle_self radius=5 ⇒ 外圈恒 5m×mul；工坊自定义 channel 技同链路数据驱动。）
        /// </summary>
        public override RangeGeometry ChannelGeometry
        {
            get
            {
                if (_ctx == null || _ctx.Plan == null || player == null) return base.ChannelGeometry;
                Vector3 origin = player.transform.position;
                Vector3 forward = player.transform.forward;
                return RangeGeometryRules.Build(
                    _ctx.Plan.Targeting,
                    _ctx.RadiusMultiplier,
                    new DdVec3(origin.x, origin.y, origin.z),
                    new DdVec3(forward.x, forward.y, forward.z));
            }
        }

        public override string ChannelName
        {
            get { return _ctx != null && !string.IsNullOrEmpty(_ctx.DisplayName) ? _ctx.DisplayName : base.ChannelName; }
        }

        public void InitFromPlan(SkillExecutionContext ctx)
        {
            _ctx = ctx ?? throw new ArgumentNullException("ctx");
            this.soul = ctx.Soul;
            this.player = ctx.Caster;
            this.skill = ctx.Skill;
            this.resolvedSkill = ctx.Resolved;

            Slot = ctx.EffectiveSlot > 0 ? ctx.EffectiveSlot : (ctx.Skill != null ? ctx.Skill.Slot : ctx.Plan.Slot);
            StartedAt = Time.time;

            DeliveryPlan d = ctx.Plan.Delivery;
            // M8-14（§8.13 O9 记债接单）：引导时长上限（默认 1800s=30min）；超限钳制 + 审计。
            // 只钳运行期时长，不改定义（定义侧写门不管时长——长引导是合法设计，上限只防误配把玩家钉死在引导里）。
            float maxDur = Mathf.Max(0.5f, d.ChannelDuration);
            float channelCap = SkillGovernanceConfig.Limits().MaxChannelSeconds;
            if (channelCap > 0f && maxDur > channelCap)
            {
                DouluoPlugin.Log.LogWarning("[PrimitiveChannel] 引导时长 " + maxDur.ToString("0.#")
                    + "s 超治理上限，钳到 " + channelCap.ToString("0.#") + "s（skill=" + ctx.Plan.SkillId + "）");
                DdGovernanceAudit.Log("channel_clamped", "-", ctx.Plan.SkillId, ctx.Plan.SkillId, "clamped",
                    "引导时长 " + maxDur.ToString("0.#") + " → " + channelCap.ToString("0.#"));
                maxDur = channelCap;
            }
            float tickInt = d.TickInterval > 0f ? d.TickInterval : SkillChannelCarrierRules.ChannelTickDefaultSeconds;
            float drainPerSec = Mathf.Max(0f, ctx.Plan.SpiritDrainPerSec);
            // D22/F10：蓄力齐放从 0 把起（每次引导新建组件，状态天然全新；显式归零防未来复用漏清）。
            _pendingShots = 0;

            expireAt = StartedAt + maxDur;
            shortcutSlot = SkillSystem.ShortcutForSlot(Slot);

            try { anim = player != null ? player.GetComponentInChildren<Animator>() : null; }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[PrimitiveChannel] animator lookup failed: " + e.Message);
                }
            }

            // M8-10：矩阵必须在移动门之前挂上（ConfigureLockMove 消费 move_policy），片长给 hold:/seg: 调度用
            channelClipSeconds = maxDur;
            ApplyMatrix(ctx.Plan.ChannelMatrix);
            // 先快照后配置：ConfigureLockMove 消费 suppressAnim 快照（口径见 DdChannelBase.CaptureSuppressState）
            CaptureSuppressState();
            ConfigureLockMove(d.LockMove, ctx.Plan.SkillId, "battleaxe_attack2");
            if (rooting || matrix.MovePolicy == SkillChannelMovePolicy.Slow) animInterval = Mathf.Max(0.35f, tickInt);

            _sm.SetMatrix(matrix);
            _sm.Begin(ctx.Plan.SkillId, maxDur, rooting, drainPerSec, tickInt, StartedAt);
            // P1-3：施放首扣要同时进「基类 spentSpirit（打断裁决实际读的字段）」与状态机账本，
            // 否则退费基数少掉首扣，refund_ratio 只退得到 drain 那一部分。
            TrackSpent(ctx.CastSpiritSpent);
            _sm.AddSpentSpirit(ctx.CastSpiritSpent);

            // 模块组装化批 B3：引导期环绕视觉（纯表现件；引导本体与派发不受它影响）。
            // 放在 Init 末尾：此时 soul/player/plan 已全部就位，且引导已被状态机正式开启——
            // 提前建会让「开启失败也留一圈剑」成为可能。
            if (SkillOrbitVisualRules.IsEnabled(d))
            {
                var orbitGo = new GameObject("dd_orbit_visual");
                _orbit = orbitGo.AddComponent<DdOrbitVisual>();
                _orbit.Init(ctx);
            }
        }

        internal override ChannelPressDecision EvaluatePress(float now)
        {
            SkillChannelAction action = _sm.HandlePress(now);
            switch (action)
            {
                case SkillChannelAction.IgnoreGuard:
                    return ChannelPressDecision.IgnoreGuard;
                case SkillChannelAction.SettleEarly:
                    return ChannelPressDecision.SettleEarly;
                default:
                    return ChannelPressDecision.Begin;
            }
        }

        void Update()
        {
            if (Finished) return;
            if (_ctx == null || soul == null || player == null || player.IsDead() || Player.m_localPlayer != player)
            {
                Cancel();
                return;
            }

            bool rightClick;
            bool escape;
            bool dodge;
            ShortcutInput.ReadChannelCancelInputs(out rightClick, out escape, out dodge);

            float now = Time.time;

            // M8-10：打断源轮询（受击/削韧/移动/死亡/切区）→ 矩阵裁决打断，命中就直接结束本帧
            PollInterruptSources(now);
            if (ConsumePendingInterrupt()) return;

            SkillChannelTick tick = _sm.Tick(
                now,
                Time.deltaTime,
                soul.Spirit,
                rightClick,
                escape,
                UiModalStack.IsAnyOpen,
                dodge);

            if (tick.Action == SkillChannelAction.Cancel)
            {
                DouluoPlugin.ShowMsg(L.F("custom_channel_cancel", _ctx.DisplayName));
                Cancel();
                return;
            }

            if (tick.Action == SkillChannelAction.ExpireSettle)
            {
                // 到期：矩阵口径下总是发终段
                SkillChannelSettle settle = _sm.SettleOnRelease(now, false);
                if (settle.EmitFinal) Release();
                else Cancel();
                return;
            }

            if (tick.Action == SkillChannelAction.OutOfSpiritSettle)
            {
                DouluoPlugin.ShowMsg(L.T("custom_charge_nospirit"));
                Release();
                return;
            }

            if (tick.Action == SkillChannelAction.HitTick)
            {
                if (_sm.SpiritDrainPerSec > 0f)
                {
                    // W2b-1（B7 channel.drain 运行时）：每秒扣魂吃 drain 曲线倍数，横轴 = 已引导秒数
                    // （tick.Elapsed，与效果块级 scaleByChannel 的 ctx.ChannelSeconds 同源同轴）。
                    // 求值单源 SkillChannelCurveRules.Evaluate——本文件不得再写第二份曲线公式；
                    // 未配置（Extras 缺失 / 曲线缺省 / rate=0 且 cap=0）⇒ 倍数恰 1.0f ⇒ 乘积与旧标量位级相同；
                    // rate=0 且 cap<1 时求值器返回 cap（可 <1，设计 §6.3 边界，运行时不为它特例）。
                    float drainMul = SkillChannelCurveRules.Evaluate(_ctx.Plan.Extras?.Channel?.Drain, tick.Elapsed);
                    float pulseCost = SkillSystem.SpendSpirit(soul, _sm.SpiritDrainPerSec * drainMul * Mathf.Max(0.1f, _sm.TickInterval));
                    if (soul.Spirit < pulseCost)
                    {
                        DouluoPlugin.ShowMsg(L.T("custom_charge_nospirit"));
                        Release();
                        return;
                    }
                    soul.Spirit -= pulseCost;
                    // 持续扣魂停回（尘拍板 2026-12-27）：引导按住逐拍扣魂 = 「持续扣魂」⇒ 在真正扣魂处落账；
                    // 结束（基类 Release / Cancel / OnDestroy）显式 Clear。拍子间隔 = 状态机 TickInterval。
                    NoteOngoingSpiritDrain(_sm.TickInterval);
                    // M8-10：记已耗魂力（打断退费基数）；W2b-1：记的是曲线缩放后的**实扣额**
                    // ⇒ refund_ratio 打断退费自动含缩放额，不需要另算「标量 × 时长」估算。
                    TrackSpent(pulseCost);
                    _sm.AddSpentSpirit(pulseCost);
                    try { soul.Save(); }
                    catch (Exception se)
                    {
                        if (DouluoPlugin.Log != null)
                        {
                            DouluoPlugin.Log.LogWarning("[PrimitiveChannel] save spirit failed: " + se.Message);
                        }
                    }
                }
                ExecutePulse(tick.Elapsed);
            }

            // 长按过窗后再松手（含组合键任一修饰键先松）：按矩阵 release_mode 裁决（缺省 = 旧行为直接结算）
            bool comboHeld = ShortcutInput.IsComboHeld(shortcutSlot, DouluoPlugin.IsTyping());
            if (_sm.RefreshHold(now, comboHeld))
            {
                SkillChannelSettle settle = _sm.SettleOnRelease(now, true);
                if (settle.Reason == SkillChannelSettleReason.ReleasedTooShort)
                {
                    // channel.min 未过：本次引导作废（不发终段）
                    DouluoPlugin.ShowMsg(L.T("custom_channel_too_short"));
                    _sm.MarkFinished();
                    Cancel();
                    return;
                }
                if (settle.EmitFinal)
                {
                    _sm.MarkFinished();
                    Release();
                    return;
                }
                if (settle.Reason == SkillChannelSettleReason.None && !_holdHinted)
                {
                    // on_complete：松手不结束，提示一次「继续按住」（提示单次，不刷屏）
                    _holdHinted = true;
                    DouluoPlugin.ShowMsg(L.T("custom_channel_hold_complete"));
                }
            }

            PlayLoopAnim();
        }

        private bool _holdHinted;

        private void ExecutePulse()
        {
            ExecutePulse(_sm.Elapsed(Time.time));
        }

        /// <summary>按已引导秒数发一次脉冲（M8-10：秒数进 ctx 供效果块级 scaleByChannel 求值）。</summary>
        private void ExecutePulse(float channelSeconds)
        {
            SkillTargetSelection sel;
            if (!ResolvePulseSelection(SkillTargetMoment.ChannelTick, out sel)) return;
            if (_ctx != null) _ctx.ChannelSeconds = channelSeconds;
            ExecutePulseWith(sel);
        }

        /// <summary>
        /// 收口片：targeting_phase 三接线之一（引导每 tick 重查）。
        /// 未声明 phase ⇒ legacyDefault=true（每 tick 重查 = 旧行为）；cast/release ⇒ 沿用快照；
        /// channel_start ⇒ 首 tick 重查、后续沿用。返回 false = 本次不该产生脉冲（仅 Release 时刻可能）。
        /// </summary>
        private bool ResolvePulseSelection(SkillTargetMoment moment, out SkillTargetSelection sel)
        {
            sel = null;
            TargetingPlan targeting = _ctx.Plan.Targeting;
            DeliveryPlan delivery = _ctx.Plan.Delivery;
            bool legacyDefault = moment == SkillTargetMoment.ChannelTick; // 每 tick 旧行为=重查；释放旧行为=不重查
            bool refresh = SkillTargetProvider.ShouldRefreshTargets(targeting, moment, _firstPulse, legacyDefault);
            if (moment == SkillTargetMoment.ChannelTick) _firstPulse = false;

            if (!refresh)
            {
                if (moment == SkillTargetMoment.Release) return false; // 释放不重查 ⇒ 无最终脉冲
                sel = _ctx.Selection;   // 沿用施放/上次快照
                return true;
            }

            if (targeting.Kind == SkillTargeting.Self && delivery.Radius > 0f)
            {
                sel = SkillTargetProvider.QuerySphereCharacters(
                    player, player.transform.position, delivery.Radius * Mathf.Max(0.1f, _ctx.RadiusMultiplier));
            }
            else
            {
                // G1：引导期重查沿用施放时解析好的地图点（未声明 map_point 的技能恒 null）
                sel = SkillTargetProvider.SelectTargets(
                    player, targeting, _ctx.RadiusMultiplier, null, null, null, null, _ctx.MapPoint);
            }
            _ctx.Selection = sel;
            return true;
        }

        private void ExecutePulseWith(SkillTargetSelection sel)
        {
            try
            {
                DeliveryPlan delivery = _ctx.Plan.Delivery;
                float scale = SkillDamageScaling.ChannelTargetScale(sel.EnemyCharacters.Count);
                Vector3 center = sel.IsSphereQuery ? sel.SphereCenter : player.transform.position;
                // ============================================================================================
                // 模块组装化批 B2：**载体派发**（灾难点②：禁双份伤害）
                // 载体 = projectile（引导×投射物）⇒ 本 tick **只发一波弹**，伤害块骑弹命中时才结算（与常规
                // SpawnVolley 同一条链）；**绝不**再调 ExecutePayloads —— 两边都做就是同一个伤害结算两次。
                // 其余载体（instant / legacy ChannelHold）保持旧行为：逐脉冲对选区直结算。
                // ============================================================================================
                if (delivery.Kind == SkillDelivery.Projectile)
                {
                    if (SkillChargeReleaseRules.IsChargeRelease(delivery))
                    {
                        // D22/F10 蓄力分支：这一拍照常扣魂/查敌（调用链不变），但**不发射**——只把拍数累计成
                        // 「已蓄把数」（每拍 +max(1,count)，上限 12）并让环绕剑圈逐拍 +1 把（纯视觉）。
                        // 松手 / 到期 / 魂力耗尽 → OnRelease 一次齐放（走同一条 SpawnVolley 链）。
                        _pendingShots = SkillChargeReleaseRules.AddPending(_pendingShots, delivery.Count);
                        if (_orbit != null) _orbit.SetCount(SkillChargeReleaseRules.VisualSwordCount(_pendingShots));
                    }
                    else
                    {
                        // 引导期选区重查已由 ResolvePulseSelection 做好；弹体生成只读方向的施放期快照
                        // （重查改的是「选中谁」，不是弹道）。
                        DdPrimitiveProjectile.SpawnVolley(_ctx);
                        // 批 B3：环绕件只知道「这一发朝哪去了」——用同一条弹道方向做朝向过渡，
                        // 不重算方向（重算 = 第二个真源，端内会出现「剑朝东飞、弹朝北飞」）。
                        if (_orbit != null) _orbit.NotifyFire(_ctx.Forward);
                    }
                }
                else
                {
                    SkillPayloadExecutor.ExecutePayloads(_ctx, sel.Characters, center, scale);
                }

                if (sel.EnemyCharacters.Count > 0)
                {
                    SkillSystem.SpawnVfx("fx_crit", player.transform.position + Vector3.up * 1.2f);
                    // 联机表现 C · Wave 2（批 E · P1）：引导每 tick 脉冲的远端重建（受 80 包/秒预算闸）
                    RemoteCastFxRuntime.SendPointFx(_ctx != null ? _ctx.Caster : null,
                        _ctx != null && _ctx.Plan != null ? _ctx.Plan.SkillId : "",
                        SkillFxEventFxKind.FxCrit, player.transform.position + Vector3.up * 1.2f);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[PrimitiveChannel] pulse failed: " + e.Message);
                }
            }
        }

        public override void Release()
        {
            SkillProjectiles.ClearActiveChannel(this);
            base.Release();
        }

        public override void Cancel()
        {
            SkillProjectiles.ClearActiveChannel(this);
            base.Cancel();
        }

        protected override void OnRelease()
        {
            // 收口片：targeting_phase 三接线之一（释放重查）。release ⇒ 释放重查并补一发最终脉冲；
            // 其余相位（含未声明）释放不重查，逐字节旧行为。
            if (_ctx != null) _ctx.ChannelSeconds = _sm.Elapsed(Time.time);
            bool chargeRelease = _ctx != null && SkillChargeReleaseRules.IsChargeRelease(_ctx.Plan.Delivery);
            if (chargeRelease)
            {
                // D22/F10：蓄力齐放——松手（含到期 / 魂力耗尽结算走 Release）时把已蓄把数**一次齐放**。
                // 一把都没蓄到 ⇒ 不发弹，提示「没有飞剑可射」。蓄力态不再走释放终段脉冲（否则两类发射叠加）。
                int shots = SkillChargeReleaseRules.ResolveReleaseShots(_pendingShots);
                if (shots > 0)
                {
                    DdPrimitiveProjectile.SpawnVolley(_ctx, shots);
                    if (_orbit != null) _orbit.NotifyFire(_ctx.Forward);
                }
                else
                {
                    DouluoPlugin.ShowMsg(L.T("custom_charge_none"));
                }
                _pendingShots = 0;
            }
            else
            {
                SkillTargetSelection sel;
                if (_ctx != null && ResolvePulseSelection(SkillTargetMoment.Release, out sel))
                {
                    ExecutePulseWith(sel);
                }
            }
            // 批 B3：环绕件收尾（过渡窗口后自毁；不淡出——武器模型没有统一材质通道）
            if (_orbit != null) { _orbit.BeginRelease(); _orbit = null; }
            string name = _ctx != null ? _ctx.DisplayName : (resolvedSkill != null ? resolvedSkill.Name : "");
            DouluoPlugin.ShowMsg(L.F("custom_channel_end", name));
        }

        /// <summary>
        /// 批 B3：取消 / 打断 / 组件销毁时把环绕件一起清掉（环绕件是独立根对象，不随引导 GameObject 走）。
        /// 走基类虚方法 <c>OnCancel</c> 而不是另立公开入口：两条结束路径（Release / Cancel）都必须过这里一次。
        /// </summary>
        protected override void OnCancel()
        {
            if (_orbit != null) { _orbit.Kill(); _orbit = null; }
        }

        /// <summary>Slice 9b B2：call base.OnDestroy() 保留基类兜底（引导被直接销毁时通知远端清场）。</summary>
        protected override void OnDestroy()
        {
            base.OnDestroy();
            // 双保险：引导组件被外部直接销毁（区加载 / 玩家下线 / TTL）时基类虚方法不会被调
            if (_orbit != null) { _orbit.Kill(); _orbit = null; }
        }
    }
}
