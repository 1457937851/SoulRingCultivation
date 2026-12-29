using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // B1（2026-12-18，mp-world-store spec §4.2 / §4.3 / §4.5）：权威写协议的纯规则层 ——
    // opCode 表 + 参数域校验 + 纯函数应用 + 错误码/人话单源。
    //
    // 服务器流程（B5 宿主负责接线）：profile.data → SoulSaveCodec.Decode → 本类 Apply(SoulSaveData, op, param, limits)
    // → 成功才 SoulSaveCodec.Encode 回 data。**服务器不信任客户端上报的结果值**，只接受「操作意图 + 参数」，
    // 结果由服务器按本类纯函数重算。失败 ⇒ 一律不改档案（Apply 先校验后落值）。
    //
    // 与 WeakAuthority（spec §4.5 P9-a）的关系：SetSpirit / ClearCooldowns 属「弱权威」数据——
    // 本地执行 + 周期上报 + 服务器只做域夹取（SetSpirit 按 limits.MaxSpirit 夹取）；它们挡不住改档客户端，
    // 但也不能由此提升等级/环/技/骨（那些走强权威 op）。
    // ============================================================================================

    /// <summary>权威写失败原因码（回执/审计/日志共用的单一数值表；新增码只许追加，禁改既有数值）。</summary>
    public enum WorldMutationErrorCode
    {
        None = 0,
        /// <summary>peer 尚未就绪（RPC_PeerInfo 未完成 / playerID 为 0）⇒ 静默丢弃不落档。</summary>
        NotReady = 1,
        /// <summary>(playerID, token) 与绑定表冲突 ⇒ 拒绝，不改档案。</summary>
        IdentityConflict = 2,
        /// <summary>未知 op 码。</summary>
        UnknownOp = 3,
        /// <summary>op 已知但不在服务器白名单。</summary>
        OpNotAllowed = 4,
        /// <summary>参数缺失或超出域。</summary>
        ParamInvalid = 5,
        /// <summary>不可逆 op 缺少 confirmed 标记。</summary>
        ConfirmationMissing = 6,
        /// <summary>限速命中。</summary>
        RateLimited = 7,
        /// <summary>档案只读（云端路径 null / 文件损坏 P12-a / 连续失败进只读 P8-a）。</summary>
        ProfileReadOnly = 8,
        /// <summary>物品出生证不匹配（§5 跨世界物品）。</summary>
        WorldUidMismatch = 9,
        /// <summary>服务器内部错误。</summary>
        ServerInternal = 10,
        /// <summary>世界库写入时新 skill_id 已被他人占用（§7.5.7 / CanSubmitOverwrite 判据；客户端自动重抽短码）。</summary>
        SkillIdTaken = 11
    }

    public static class WorldMutationErrorZh
    {
        /// <summary>身份冲突提示本地化键（spec §3.3 / §5.4，F-4）。</summary>
        public const string L10nKeyIdentityConflict = "world_profile_conflict";

        /// <summary>身份冲突人话中文单源（回落用；与 Localization.cs 的 world_profile_conflict 中文条逐字一致）。</summary>
        public const string IdentityConflictZh = "你的角色身份与本世界绑定记录冲突，本次操作未生效（多为房主改了「跨平台游戏」设置，改回与首次开服一致即可恢复；或联系房主）";

        /// <summary>错误码 → 人话单源（回执 errZh / 居中提示 / 审计共用；身份冲突走 L.T(key) 回落中文单源）。</summary>
        public static string Of(WorldMutationErrorCode code)
        {
            switch (code)
            {
                case WorldMutationErrorCode.None: return "";
                case WorldMutationErrorCode.NotReady: return "房主尚未就绪，请稍后重试";
                case WorldMutationErrorCode.IdentityConflict: return L.TOr(L10nKeyIdentityConflict, IdentityConflictZh);
                case WorldMutationErrorCode.UnknownOp: return "不支持的成长操作";
                case WorldMutationErrorCode.OpNotAllowed: return "该操作未获房主允许";
                case WorldMutationErrorCode.ParamInvalid: return "操作参数不合法，本次操作未生效";
                case WorldMutationErrorCode.ConfirmationMissing: return "该操作不可逆，需要二次确认";
                case WorldMutationErrorCode.RateLimited: return "操作过于频繁，请稍后再试";
                case WorldMutationErrorCode.ProfileReadOnly: return "世界档案处于只读保护状态，本次会话进度不会保存";
                case WorldMutationErrorCode.WorldUidMismatch: return "该物品来自别的世界，无法在本世界使用";
                case WorldMutationErrorCode.ServerInternal: return "房主处理失败，请稍后重试";
                case WorldMutationErrorCode.SkillIdTaken: return "该技能 id 已被占用，请重新复制生成新 id";
                default: return "未知错误";
            }
        }
    }
}

namespace DouluoDalu
{
    /// <summary>世界权威写的 op 码表（单源；对齐 AdminRemoteOps 的 Known / ServerAllowed 双表风格）。</summary>
    public static class WorldMutationOps
    {
        public const int OpUnknown = 0;
        /// <summary>吸收魂环。param: year[100..999999] + affixCsv(可选) + slot(可选，0/缺省=自动下一槽)。</summary>
        public const int OpAbsorbRing = 1;
        /// <summary>学技能（环授予 / 管理员加技）。param: wuhunId/skillId/type/slot[/order/ringYear/element/affixCount/prefix/name/defHash]。</summary>
        public const int OpGrantSkill = 2;
        /// <summary>融合魂骨。param: slot(head/torso/armL/armR/legL/legR) + year[100..999999] + affix(可选)。</summary>
        public const int OpAddBone = 3;
        /// <summary>卸下魂骨（字段层；宿主另做退包事务）。param: slot。</summary>
        public const int OpRemoveBone = 4;
        /// <summary>加经验。param: xpAmount[1..10000000]。</summary>
        public const int OpAddExp = 5;
        /// <summary>弱权威：上报魂力。param: spirit（夹取到 [0, limits.MaxSpirit]）。</summary>
        public const int OpSetSpirit = 6;
        /// <summary>弱权威：清空冷却文本（dd_cd）。</summary>
        public const int OpClearCooldowns = 7;
        /// <summary>觉醒（从无武魂到有武魂；清旧魂技与精调表、契合归零）。param: soulId + soulCategory + modelTier(可选)。</summary>
        public const int OpAwaken = 8;
        /// <summary>洗练 v2（FullClearReroll：清技/清环/清冷却/契合减半/洗练+1/等级钳 10）。param 同 Awaken。</summary>
        public const int OpReroll = 9;
        /// <summary>换魂（FullClear：清技/清环/清冷却，契合与洗练次数不变，等级钳 10）。param 同 Awaken。</summary>
        public const int OpSwitchSoul = 10;
        /// <summary>清技·全清（同时清空精调表）。</summary>
        public const int OpClearSkillsAll = 11;
        /// <summary>清技·按技能。param: skillId。</summary>
        public const int OpClearSkillOne = 12;
        /// <summary>魂技槽位互换。param: fromSlot + toSlot（1..MaxSlots；第 7 位真身槽禁换）。</summary>
        public const int OpMoveSkillSlot = 13;
        /// <summary>精调设置。param: skillId + damage(可选) + cooldown(可选)，至少一段；服务端按规则钳制。</summary>
        public const int OpTuneSet = 14;
        /// <summary>精调归零。param: skillId。</summary>
        public const int OpTuneReset = 15;
        /// <summary>B9 受控扩展（B6 O2）：魂肴生效态（强权威）。param: activeFoods（编码文本，空串=清空）。写 food 子对象。</summary>
        public const int OpSetActiveFoods = 16;
        /// <summary>B9 受控扩展（B6 O2，弱权威 P9-a）：魂肴冷却时间戳。param: foodCooldownsJson（键白名单 + 非负有限时间戳）。写 food 子对象。</summary>
        public const int OpSetFoodCooldowns = 17;
        /// <summary>B9 受控扩展（B5 移交 O9）：契合度设置（强权威）。param: mastery[0..100]。</summary>
        public const int OpSetMastery = 18;
        /// <summary>B9 受控扩展（B5 移交）：演出覆盖层文本（强权威）。param: overlay（编码文本，空串=清空）。</summary>
        public const int OpSetPresentationOverlay = 19;
        /// <summary>B9 受控扩展（B5 移交 O9）：删除魂环（强权威，dd_trimrings 口径）。param: slot。</summary>
        public const int OpRemoveRing = 20;
        /// <summary>
        /// 成长路线批 B2（spec §2.4，强权威）：设置当前路线（写 growth 子对象 growth_route 键）。
        /// param: wuhunId（必填，须 == data.SoulId）+ route（GrowthRouteCodec 路线串；空串 = 清空当前路线）。
        /// 服务器归一化：已获得槽（data.Skills 里 Slot==N 的记录）忽略客户端写入、保留现状。
        /// </summary>
        public const int OpSetGrowthRoute = 21;
        /// <summary>
        /// 成长路线批 B2（spec §2.4，强权威）：设置/清除一个预设位（写 growth 子对象 growth_preset_{index} 键）。
        /// param: index(1..6) + entry（GrowthRouteCodec 预设串；空串 = 清除该预设位）。
        /// </summary>
        public const int OpSetGrowthPreset = 22;

        private static readonly int[] KnownOps = { OpAbsorbRing, OpGrantSkill, OpAddBone, OpRemoveBone, OpAddExp, OpSetSpirit, OpClearCooldowns, OpAwaken, OpReroll, OpSwitchSoul, OpClearSkillsAll, OpClearSkillOne, OpMoveSkillSlot, OpTuneSet, OpTuneReset, OpSetActiveFoods, OpSetFoodCooldowns, OpSetMastery, OpSetPresentationOverlay, OpRemoveRing, OpSetGrowthRoute, OpSetGrowthPreset };
        private static readonly int[] ServerAllowedOps = { OpAbsorbRing, OpGrantSkill, OpAddBone, OpRemoveBone, OpAddExp, OpSetSpirit, OpClearCooldowns, OpAwaken, OpReroll, OpSwitchSoul, OpClearSkillsAll, OpClearSkillOne, OpMoveSkillSlot, OpTuneSet, OpTuneReset, OpSetActiveFoods, OpSetFoodCooldowns, OpSetMastery, OpSetPresentationOverlay, OpRemoveRing, OpSetGrowthRoute, OpSetGrowthPreset };

        public static IReadOnlyList<int> AllKnownOps { get { return KnownOps; } }
        public static IReadOnlyList<int> ServerAllowed { get { return ServerAllowedOps; } }

        public static bool IsKnownOp(int opCode)
        {
            for (int i = 0; i < KnownOps.Length; i++) if (KnownOps[i] == opCode) return true;
            return false;
        }

        public static bool IsServerAllowed(int opCode)
        {
            for (int i = 0; i < ServerAllowedOps.Length; i++) if (ServerAllowedOps[i] == opCode) return true;
            return false;
        }

        /// <summary>op 是否需要二次确认（不可逆：换魂/洗练/清技/卸下魂骨/精调归零）。</summary>
        public static bool IsIrreversible(int opCode)
        {
            return opCode == OpReroll || opCode == OpSwitchSoul || opCode == OpClearSkillsAll
                || opCode == OpClearSkillOne || opCode == OpRemoveBone || opCode == OpTuneReset
                || opCode == OpRemoveRing;
        }
    }
}

namespace DouluoDalu
{
    /// <summary>
    /// 服务器口径的域与上限制（D13：读→改→写只能在服务器进程用服务器口径 MaxSlots 执行）。
    /// 宿主（B5）按服务器配置与当前魂力上限填好后传入；默认值 = 出厂口径，便于离线穷举。
    /// </summary>
    public sealed class WorldMutationLimits
    {
        /// <summary>服务器口径最大魂环/魂技位数（1..9，默认 9）。</summary>
        public int MaxSlots = SkillSlotRules.DefaultMaxSlots;

        /// <summary>魂力等级上限（cfg [成长]魂力等级上限）。</summary>
        public int MaxLevel = 99;

        public int MinRingYear = AdminPanelRules.MinRingYear;
        public int MaxRingYear = AdminPanelRules.MaxRingYear;
        public int MinXpGrant = AdminPanelRules.MinGrantXp;
        public int MaxXpGrant = AdminPanelRules.MaxGrantXp;

        /// <summary>B1 默认 9 环出厂槽位上限表（与 <see cref="SoulProgression.DefaultRingCaps"/> 同源；宿主可注入 cfg 值）。</summary>
        public int[] RingCaps = SoulProgression.DefaultRingCaps;

        /// <summary>弱权威魂力上限：宿主按服务器当前魂力上限注入；默认无上限（仍拒 NaN/Infinity）。</summary>
        public float MaxSpirit = float.PositiveInfinity;

        /// <summary>
        /// B5 返工 B（spec §4.2 / B1 移交 #5）：吸环溢出上限的体质加成系数（cap × (1 + CapBonusPct)）。
        /// 默认 0 ⇒ 与 B1 旧行为逐位一致；宿主服务器侧按「加环前的已吸环体质词缀 + cfg 体质加成」注入。
        /// </summary>
        public float CapBonusPct = 0f;

        /// <summary>B5 返工 B：升级/溢出经验曲线基数（cfg [成长]升级经验基数，默认 320 = 出厂值，与客机 SoulMath 同源）。</summary>
        public float XpCurveBase = 320f;

        /// <summary>B5 返工 B：升级/溢出经验曲线指数（cfg [成长]升级经验指数，默认 0.90 = 出厂值）。</summary>
        public float XpCurvePow = 0.90f;

        /// <summary>前期升级经验折扣：前期等级阈值（cfg [成长]前期等级阈值，默认 20；与客机 SoulMath 同源）。</summary>
        public int XpEarlyLevelThreshold = SoulProgression.DefaultEarlyLevelThreshold;

        /// <summary>前期升级经验折扣：前期经验倍率（cfg [成长]前期经验倍率，默认 0.45；与客机 SoulMath 同源）。</summary>
        public float XpEarlyMult = SoulProgression.DefaultEarlyMult;

        public static WorldMutationLimits Default { get { return new WorldMutationLimits(); } }
    }

    /// <summary>一次 op 应用的结果（Ok=false 时 ErrorCode/ErrorZh 均非空，档案保持原样）。</summary>
    public sealed class WorldMutationResult
    {
        public bool Ok;
        public WorldMutationErrorCode ErrorCode;
        public string ErrorZh = "";

        public static WorldMutationResult Success()
        {
            return new WorldMutationResult { Ok = true, ErrorCode = WorldMutationErrorCode.None, ErrorZh = "" };
        }

        public static WorldMutationResult Fail(WorldMutationErrorCode code)
        {
            return new WorldMutationResult { Ok = false, ErrorCode = code, ErrorZh = WorldMutationErrorZh.Of(code) };
        }

        public static WorldMutationResult Fail(WorldMutationErrorCode code, string detailZh)
        {
            return new WorldMutationResult
            {
                Ok = false,
                ErrorCode = code,
                ErrorZh = string.IsNullOrEmpty(detailZh) ? WorldMutationErrorZh.Of(code) : detailZh
            };
        }
    }
}

namespace DouluoDalu
{
    /// <summary>权威写纯函数：参数域校验 + 在服务器副本 <see cref="SoulSaveData"/> 上重算结果。零 catch、零 IO。</summary>
    public static class WorldMutationRules
    {
        /// <summary>
        /// 应用一次成长变更。校验不过 ⇒ 返回 Ok=false 且 **不改 <paramref name="data"/> 任何字段**；
        /// 成功 ⇒ 就地改写 <paramref name="data"/>（调用方随后 SoulSaveCodec.Encode 回 profile.data）。
        /// </summary>
        public static WorldMutationResult Apply(SoulSaveData data, int opCode,
                                                IDictionary<string, string> param, WorldMutationLimits limits)
        {
            return Apply(data, null, null, opCode, param, limits);
        }

        /// <summary>
        /// B9 受控扩展（向后兼容）：在旧 4 参重载基础上增加 <paramref name="food"/>（世界档案 food 子对象，
        /// WorldProfileFoodKeys 键族；非 food op 传 null 亦可）。既有 15 op 行为逐位不变。
        /// </summary>
        public static WorldMutationResult Apply(SoulSaveData data, IDictionary<string, string> food, int opCode,
                                                IDictionary<string, string> param, WorldMutationLimits limits)
        {
            return Apply(data, food, null, opCode, param, limits);
        }

        /// <summary>
        /// 成长路线批 B2（spec §2.4）：在 5 参重载基础上再增 <paramref name="growth"/>（世界档案 growth 子对象，
        /// WorldProfileGrowthKeys 键族；非 growth op 传 null 亦可）。op 21/22 写 growth；
        /// Awaken/Reroll/SwitchSoul 成功时同步清空 growth_route（保留预设，spec §2.5）。
        /// </summary>
        public static WorldMutationResult Apply(SoulSaveData data, IDictionary<string, string> food,
                                                IDictionary<string, string> growth, int opCode,
                                                IDictionary<string, string> param, WorldMutationLimits limits)
        {
            if (data == null) return WorldMutationResult.Fail(WorldMutationErrorCode.ServerInternal, "档案数据缺失");
            if (!WorldMutationOps.IsKnownOp(opCode)) return WorldMutationResult.Fail(WorldMutationErrorCode.UnknownOp);
            if (!WorldMutationOps.IsServerAllowed(opCode)) return WorldMutationResult.Fail(WorldMutationErrorCode.OpNotAllowed);
            if (limits == null) limits = new WorldMutationLimits();
            int maxSlots = SkillSlotRules.ClampMaxSlots(limits.MaxSlots);
            if (param == null) param = EmptyParams;

            switch (opCode)
            {
                case WorldMutationOps.OpAbsorbRing: return ApplyAbsorbRing(data, param, limits, maxSlots);
                case WorldMutationOps.OpGrantSkill: return ApplyGrantSkill(data, param, maxSlots);
                case WorldMutationOps.OpAddBone: return ApplyAddBone(data, param, limits);
                case WorldMutationOps.OpRemoveBone: return ApplyRemoveBone(data, param);
                case WorldMutationOps.OpAddExp: return ApplyAddExp(data, param, limits);
                case WorldMutationOps.OpSetSpirit: return ApplySetSpirit(data, param, limits);
                case WorldMutationOps.OpClearCooldowns: data.CooldownsText = ""; return WorldMutationResult.Success();
                case WorldMutationOps.OpAwaken: return ApplyAwaken(data, param, growth);
                case WorldMutationOps.OpReroll: return ApplyReset(data, param, limits, true, growth);
                case WorldMutationOps.OpSwitchSoul: return ApplyReset(data, param, limits, false, growth);
                case WorldMutationOps.OpClearSkillsAll: return ApplyClearSkillsAll(data);
                case WorldMutationOps.OpClearSkillOne: return ApplyClearSkillOne(data, param);
                case WorldMutationOps.OpMoveSkillSlot: return ApplyMoveSkillSlot(data, param, maxSlots);
                case WorldMutationOps.OpTuneSet: return ApplyTuneSet(data, param, limits);
                case WorldMutationOps.OpTuneReset: return ApplyTuneReset(data, param);
                case WorldMutationOps.OpSetActiveFoods: return ApplySetActiveFoods(food, param);
                case WorldMutationOps.OpSetFoodCooldowns: return ApplySetFoodCooldowns(food, param);
                case WorldMutationOps.OpSetMastery: return ApplySetMastery(data, param);
                case WorldMutationOps.OpSetPresentationOverlay: return ApplySetPresentationOverlay(data, param);
                case WorldMutationOps.OpRemoveRing: return ApplyRemoveRing(data, param, limits, maxSlots);
                case WorldMutationOps.OpSetGrowthRoute: return ApplySetGrowthRoute(data, growth, param);
                case WorldMutationOps.OpSetGrowthPreset: return ApplySetGrowthPreset(growth, param);
                default: return WorldMutationResult.Fail(WorldMutationErrorCode.UnknownOp);
            }
        }

        private static readonly Dictionary<string, string> EmptyParams = new Dictionary<string, string>(StringComparer.Ordinal);

        private static string GetString(IDictionary<string, string> p, string key)
        {
            string v;
            return p.TryGetValue(key, out v) && v != null ? v.Trim() : "";
        }

        private static bool TryGetRequired(IDictionary<string, string> p, string key, out string value)
        {
            string raw;
            if (!p.TryGetValue(key, out raw) || raw == null || raw.Trim().Length == 0) { value = ""; return false; }
            value = raw.Trim();
            return true;
        }

        private static bool TryReadInt(IDictionary<string, string> p, string key, bool required, out int value, out bool present)
        {
            value = 0;
            present = false;
            string raw;
            if (!p.TryGetValue(key, out raw) || raw == null || raw.Trim().Length == 0) return !required;
            if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return false;
            present = true;
            return true;
        }

        // ---------------- 魂环 ----------------

        private static WorldMutationResult ApplyAbsorbRing(SoulSaveData data, IDictionary<string, string> p,
                                                          WorldMutationLimits limits, int maxSlots)
        {
            int year;
            bool present;
            if (!TryReadInt(p, "year", true, out year, out present) || !present
                || year < limits.MinRingYear || year > limits.MaxRingYear)
            {
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂环年份超出允许范围");
            }
            int slot;
            bool slotPresent;
            if (!TryReadInt(p, "slot", false, out slot, out slotPresent))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂环槽位不是整数");

            List<AbsorbedRingRecord> rings = data.Rings ?? new List<AbsorbedRingRecord>();
            int occupied = 0;
            for (int i = 0; i < rings.Count; i++) if (rings[i] != null) occupied++;
            if (occupied >= maxSlots)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂环槽已满");
            if (!SoulProgression.CanAbsorbRingAtLevel(data.Level, occupied, limits.MaxLevel))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "等级不足，无法吸收下一魂环");

            int targetSlot;
            if (!slotPresent || slot <= 0)
            {
                targetSlot = 1;
                for (int i = 0; i < rings.Count; i++)
                {
                    AbsorbedRingRecord r = rings[i];
                    if (r != null && r.Slot >= targetSlot) targetSlot = r.Slot + 1;
                }
            }
            else
            {
                targetSlot = slot;
                if (targetSlot > maxSlots)
                    return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂环槽位超出上限");
                for (int i = 0; i < rings.Count; i++)
                {
                    if (rings[i] != null && rings[i].Slot == targetSlot)
                        return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "目标魂环槽已被占用");
                }
            }
            if (targetSlot < 1 || targetSlot > maxSlots)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂环槽位超出上限");

            var record = new AbsorbedRingRecord { Slot = targetSlot, Year = year, AffixIds = SplitAffixCsv(GetString(p, "affixCsv")) };
            if (data.Rings == null) data.Rings = rings;
            rings.Add(record);

            int[] caps = limits.RingCaps;
            float cap = (caps != null && targetSlot - 1 < caps.Length) ? caps[targetSlot - 1] : SoulProgression.CapForSlot(targetSlot);
            // B5 返工 B：与客机 AbsorbCapWithBonusForSlot 的 cap×(1+CfgPhysiqueBonus+PhysiqueBonus) 同式
            // （宿主把体质加成折入 CapBonusPct；默认 0 ⇒ B1 旧行为不变）。
            cap = cap * (1f + limits.CapBonusPct);
            float overflow = SoulProgression.OverflowXp(year, cap, data.Level, limits.MaxLevel, limits.XpCurveBase, limits.XpCurvePow, limits.XpEarlyLevelThreshold, limits.XpEarlyMult);
            int level = data.Level;
            float exp = data.Exp + (overflow > 0f ? overflow : 0f);
            SoulProgression.ApplyXp(limits.MaxLevel, occupied + 1, ref level, ref exp, null, limits.XpCurveBase, limits.XpCurvePow, limits.XpEarlyLevelThreshold, limits.XpEarlyMult);
            data.Level = level;
            data.Exp = exp;
            return WorldMutationResult.Success();
        }

        private static List<string> SplitAffixCsv(string csv)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(csv)) return list;
            string[] parts = csv.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string s = parts[i].Trim();
                if (s.Length > 0) list.Add(s);
            }
            return list;
        }

        // ---------------- 魂技 ----------------

        private static WorldMutationResult ApplyGrantSkill(SoulSaveData data, IDictionary<string, string> p, int maxSlots)
        {
            string skillId;
            string wuhunId;
            string type;
            if (!TryGetRequired(p, "skillId", out skillId)
                || skillId.Length > SkillRegistryLimits.MaxSkillIdLength)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂技 id 为空或超长");
            if (!TryGetRequired(p, "wuhunId", out wuhunId))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "缺少武魂 id");
            if (!TryGetRequired(p, "type", out type))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "缺少魂技类型");
            bool isTrueBody = string.Equals(type, SkillSlotRules.TrueBodyType, StringComparison.Ordinal);
            if (!isTrueBody && SkillIdFormat.CanonicalType(type).Length == 0)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂技类型不合法");

            int slot;
            bool slotPresent;
            if (!TryReadInt(p, "slot", true, out slot, out slotPresent) || !slotPresent || slot < 1 || slot > maxSlots)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂技槽位超出范围");
            int order;
            bool orderPresent;
            if (!TryReadInt(p, "order", false, out order, out orderPresent)
                || (orderPresent && (order < 1 || order > maxSlots)))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂技顺序超出范围");
            if (!orderPresent) order = slot;
            int ringYear;
            bool yearPresent;
            if (!TryReadInt(p, "ringYear", false, out ringYear, out yearPresent) || (yearPresent && ringYear < 0))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂技环年份不合法");
            int affixCount;
            bool affixPresent;
            if (!TryReadInt(p, "affixCount", false, out affixCount, out affixPresent)
                || (affixPresent && (affixCount < 1 || affixCount > 9)))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂技词缀数超出范围");
            if (!affixPresent) affixCount = 1;

            List<SkillRefRecord> skills = data.Skills ?? new List<SkillRefRecord>();
            for (int i = 0; i < skills.Count; i++)
            {
                SkillRefRecord s = skills[i];
                if (s == null) continue;
                if (string.Equals(s.SkillId, skillId, StringComparison.Ordinal))
                    return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "已学习该魂技");
                if (s.Slot == slot)
                    return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "目标魂技槽已被占用");
            }
            if (skills.Count >= maxSlots)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂技槽已满");

            var record = new SkillRefRecord
            {
                WuhunId = wuhunId,
                SkillId = skillId,
                Name = GetString(p, "name"),
                Type = type,
                Slot = slot,
                Order = order,
                RingYear = ringYear,
                Element = GetString(p, "element"),
                AffixCount = affixCount,
                Prefix = GetString(p, "prefix"),
                DefHash = GetString(p, "defHash")
            };
            if (data.Skills == null) data.Skills = skills;
            skills.Add(record);
            return WorldMutationResult.Success();
        }

        // ---------------- 魂骨 ----------------

        private static WorldMutationResult ApplyAddBone(SoulSaveData data, IDictionary<string, string> p, WorldMutationLimits limits)
        {
            string slot;
            if (!TryGetRequired(p, "slot", out slot) || !IsBoneSlot(slot))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂骨槽位不合法");
            int year;
            bool yearPresent;
            if (!TryReadInt(p, "year", true, out year, out yearPresent) || !yearPresent
                || year < limits.MinRingYear || year > limits.MaxRingYear)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂骨年份超出允许范围");

            List<BoneEntry> bones = data.Bones ?? new List<BoneEntry>();
            int oldIndex = -1;
            for (int i = 0; i < bones.Count; i++)
            {
                if (bones[i] != null && string.Equals(bones[i].Slot, slot, StringComparison.Ordinal)) { oldIndex = i; break; }
            }
            if (oldIndex >= 0 && bones[oldIndex].Year >= year)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "该部位已有更强或同年的魂骨");
            if (oldIndex >= 0) bones.RemoveAt(oldIndex);
            bones.Add(new BoneEntry { Slot = slot, Year = year, Affix = GetString(p, "affix") });
            if (data.Bones == null) data.Bones = bones;
            return WorldMutationResult.Success();
        }

        private static WorldMutationResult ApplyRemoveBone(SoulSaveData data, IDictionary<string, string> p)
        {
            string slot;
            if (!TryGetRequired(p, "slot", out slot) || !IsBoneSlot(slot))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂骨槽位不合法");
            List<BoneEntry> bones = data.Bones;
            if (bones == null) return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "该部位没有魂骨");
            for (int i = 0; i < bones.Count; i++)
            {
                if (bones[i] != null && string.Equals(bones[i].Slot, slot, StringComparison.Ordinal))
                {
                    bones.RemoveAt(i);
                    return WorldMutationResult.Success();
                }
            }
            return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "该部位没有魂骨");
        }

        private static bool IsBoneSlot(string slot)
        {
            for (int i = 0; i < SoulBoneRules.Slots.Length; i++)
                if (string.Equals(SoulBoneRules.Slots[i], slot, StringComparison.Ordinal)) return true;
            return false;
        }

        // ---------------- 经验 / 魂力 / 冷却（弱权威） ----------------

        private static WorldMutationResult ApplyAddExp(SoulSaveData data, IDictionary<string, string> p, WorldMutationLimits limits)
        {
            int amount;
            bool present;
            if (!TryReadInt(p, "xpAmount", true, out amount, out present) || !present
                || amount < limits.MinXpGrant || amount > limits.MaxXpGrant)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "经验数值超出允许范围");
            int level = data.Level;
            float exp = data.Exp + amount;
            if (float.IsNaN(exp) || float.IsInfinity(exp))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "经验数值溢出");
            SoulProgression.ApplyXp(limits.MaxLevel, data.RingsAbsorbed, ref level, ref exp, null, limits.XpCurveBase, limits.XpCurvePow, limits.XpEarlyLevelThreshold, limits.XpEarlyMult);
            data.Level = level;
            data.Exp = exp;
            return WorldMutationResult.Success();
        }

        private static WorldMutationResult ApplySetSpirit(SoulSaveData data, IDictionary<string, string> p, WorldMutationLimits limits)
        {
            string raw;
            if (!p.TryGetValue("spirit", out raw) || string.IsNullOrEmpty(raw))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂力值为空");
            float spirit;
            if (!float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out spirit)
                || float.IsNaN(spirit) || float.IsInfinity(spirit))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂力值不是有限数字");
            if (spirit < 0f) spirit = 0f;
            if (spirit > limits.MaxSpirit) spirit = limits.MaxSpirit;
            data.Spirit = spirit;
            return WorldMutationResult.Success();
        }

        // ---------------- 觉醒 / 洗练 / 换魂 ----------------

        private static bool TryReadSoulParams(IDictionary<string, string> p, out string soulId, out string category, out int modelTier)
        {
            soulId = "";
            category = "";
            modelTier = 0;
            if (!TryGetRequired(p, "soulId", out soulId)) return false;
            WuhunDef def = WuhunData.ById(soulId);
            if (def == null) return false;
            if (!TryGetRequired(p, "soulCategory", out category)) return false;
            if (!string.Equals(def.Category, category, StringComparison.Ordinal)) return false;
            bool present;
            if (!TryReadInt(p, "modelTier", false, out modelTier, out present)) return false;
            return modelTier >= 0;
        }

        private static WorldMutationResult ApplyAwaken(SoulSaveData data, IDictionary<string, string> p,
                                                       IDictionary<string, string> growth)
        {
            string soulId;
            string category;
            int modelTier;
            if (!TryReadSoulParams(p, out soulId, out category, out modelTier))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "武魂 id / 类别不合法");
            // 成长路线批 B2（spec §2.5 生命周期）：觉醒（无武魂→有武魂）清空当前路线，预设保留。
            ClearGrowthRoute(growth);
            // 觉醒 = 从无武魂到有武魂：旧魂技与精调表一律作废（2026-12-08 尘拍板：洗练终态 = 普通武魂技能 0 条）
            data.Skills = new List<SkillRefRecord>();
            data.TuneText = "";
            data.SoulId = soulId;
            data.SoulCategory = category;
            data.ModelTier = modelTier;
            data.Mastery = 0f;
            return WorldMutationResult.Success();
        }

        private static WorldMutationResult ApplyReset(SoulSaveData data, IDictionary<string, string> p,
                                                      WorldMutationLimits limits, bool reroll,
                                                      IDictionary<string, string> growth)
        {
            string soulId;
            string category;
            int modelTier;
            if (!TryReadSoulParams(p, out soulId, out category, out modelTier))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "武魂 id / 类别不合法");
            // 成长路线批 B2（spec §2.5 生命周期）：洗练（FullClearReroll）与换魂（FullClear）均清空当前路线，预设保留。
            ClearGrowthRoute(growth);
            SoulResetRules.Variant variant = reroll ? SoulResetRules.Variant.FullClearReroll : SoulResetRules.Variant.FullClear;
            SoulResetRules.ClearScope scope = SoulResetRules.ScopeFor(variant);
            if ((scope & SoulResetRules.ClearScope.Skills) != 0) data.Skills = new List<SkillRefRecord>();
            if ((scope & SoulResetRules.ClearScope.Rings) != 0) data.Rings = new List<AbsorbedRingRecord>();
            if ((scope & SoulResetRules.ClearScope.Cooldowns) != 0) data.CooldownsText = "";
            if ((scope & SoulResetRules.ClearScope.Skills) != 0) data.TuneText = "";
            data.Mastery = SoulResetRules.ApplyMastery(data.Mastery, variant);
            data.RerollCount = data.RerollCount + SoulResetRules.RerollDeltaFor(variant);
            int clampedLevel;
            float clampedExp;
            SoulResetRules.SyncLevelAfterFullClear(data.Level, data.Exp, limits.MaxLevel, out clampedLevel, out clampedExp);
            data.Level = clampedLevel;
            data.Exp = clampedExp;
            data.SoulId = soulId;
            data.SoulCategory = category;
            data.ModelTier = modelTier;
            return WorldMutationResult.Success();
        }

        // ---------------- 魂技清理 / 槽位互换 / 精调 ----------------

        private static WorldMutationResult ApplyClearSkillsAll(SoulSaveData data)
        {
            data.Skills = new List<SkillRefRecord>();
            data.TuneText = "";
            return WorldMutationResult.Success();
        }

        private static WorldMutationResult ApplyClearSkillOne(SoulSaveData data, IDictionary<string, string> p)
        {
            string skillId;
            if (!TryGetRequired(p, "skillId", out skillId))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "缺少魂技 id");
            if (data.Skills == null) return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "未学习该魂技");
            for (int i = 0; i < data.Skills.Count; i++)
            {
                SkillRefRecord s = data.Skills[i];
                if (s == null || !string.Equals(s.SkillId, skillId, StringComparison.Ordinal)) continue;
                data.Skills.RemoveAt(i);
                Dictionary<string, TuneEntry> table = TuneInvestmentRules.ParseTable(data.TuneText);
                table.Remove(skillId);
                data.TuneText = TuneInvestmentRules.FormatTable(table);
                return WorldMutationResult.Success();
            }
            return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "未学习该魂技");
        }

        private static WorldMutationResult ApplyMoveSkillSlot(SoulSaveData data, IDictionary<string, string> p, int maxSlots)
        {
            int fromSlot;
            int toSlot;
            bool a;
            bool b;
            if (!TryReadInt(p, "fromSlot", true, out fromSlot, out a) || !a
                || !TryReadInt(p, "toSlot", true, out toSlot, out b) || !b)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "槽位不是整数");
            if (fromSlot < 1 || fromSlot > maxSlots || toSlot < 1 || toSlot > maxSlots || fromSlot == toSlot)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "槽位超出范围或相同");
            if (SkillSlotRules.IsReservedSlot(fromSlot) || SkillSlotRules.IsReservedSlot(toSlot))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "第 7 魂技位固定为武魂真身，禁换入换出");
            if (data.Skills == null) return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "槽位没有魂技");
            SkillRefRecord left = null;
            SkillRefRecord right = null;
            for (int i = 0; i < data.Skills.Count; i++)
            {
                SkillRefRecord s = data.Skills[i];
                if (s == null) continue;
                if (s.Slot == fromSlot) left = s;
                if (s.Slot == toSlot) right = s;
            }
            if (left == null || right == null) return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "槽位没有魂技");
            left.Slot = toSlot;
            right.Slot = fromSlot;
            return WorldMutationResult.Success();
        }

        private static SkillRefRecord FindSkill(SoulSaveData data, string skillId)
        {
            if (data.Skills == null || string.IsNullOrEmpty(skillId)) return null;
            for (int i = 0; i < data.Skills.Count; i++)
            {
                SkillRefRecord s = data.Skills[i];
                if (s != null && string.Equals(s.SkillId, skillId, StringComparison.Ordinal)) return s;
            }
            return null;
        }

        private static bool IsTunableRecord(SkillRefRecord s)
        {
            if (s == null || string.IsNullOrEmpty(s.SkillId)) return false;
            if (SkillIdFormat.IsPassiveType(s.Type)) return false;
            if (string.Equals(s.Type, SkillSlotRules.TrueBodyType, StringComparison.Ordinal)) return false;
            return true;
        }

        private static WorldMutationResult ApplyTuneSet(SoulSaveData data, IDictionary<string, string> p, WorldMutationLimits limits)
        {
            string skillId;
            if (!TryGetRequired(p, "skillId", out skillId))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "缺少魂技 id");
            int damage;
            int cooldown;
            bool hasDamageInput;
            bool hasCooldownInput;
            if (!TryReadInt(p, "damage", false, out damage, out hasDamageInput)
                || !TryReadInt(p, "cooldown", false, out cooldown, out hasCooldownInput))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "精调数值不是整数");
            if (!hasDamageInput && !hasCooldownInput)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "至少需要伤害段或 CD 段之一");
            SkillRefRecord skill = FindSkill(data, skillId);
            if (skill == null)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "未学习该魂技");
            if (!IsTunableRecord(skill))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "该魂技不参与精调（被动/真身）");
            if (data.Mastery + 1e-3f < TuneInvestmentRules.FullMastery)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "契合度未满 100%，无法调整精调");

            Dictionary<string, TuneEntry> table = TuneInvestmentRules.ParseTable(data.TuneText);
            TuneEntry stored = TuneInvestmentRules.Get(table, skillId);
            int ringYear = skill.RingYear > 0 ? skill.RingYear : 0;
            int nextDamage = hasDamageInput
                ? TuneInvestmentRules.ClampDamageInvestment(damage, ringYear, limits.MaxSpirit)
                : stored.Damage;
            int nextCooldown = hasCooldownInput
                ? TuneInvestmentRules.ClampCooldownInvestment(cooldown)
                : stored.Cooldown;
            if (nextDamage > 0 || nextCooldown > 0) table[skillId] = new TuneEntry(nextDamage, nextCooldown);
            else table.Remove(skillId);
            data.TuneText = TuneInvestmentRules.FormatTable(table);
            return WorldMutationResult.Success();
        }

        private static WorldMutationResult ApplyTuneReset(SoulSaveData data, IDictionary<string, string> p)
        {
            string skillId;
            if (!TryGetRequired(p, "skillId", out skillId))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "缺少魂技 id");
            SkillRefRecord skill = FindSkill(data, skillId);
            if (skill == null)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "未学习该魂技");
            if (!IsTunableRecord(skill))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "该魂技不参与精调（被动/真身）");
            if (data.Mastery + 1e-3f < TuneInvestmentRules.FullMastery)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "契合度未满 100%，无法调整精调");
            Dictionary<string, TuneEntry> table = TuneInvestmentRules.ParseTable(data.TuneText);
            table.Remove(skillId);
            data.TuneText = TuneInvestmentRules.FormatTable(table);
            return WorldMutationResult.Success();
        }

        // ---------------- B9 受控扩展：魂肴族（food 子对象，强/弱分离） ----------------

        private static WorldMutationResult ApplySetActiveFoods(IDictionary<string, string> food, IDictionary<string, string> p)
        {
            if (food == null) return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "缺少魂肴子对象");
            if (food.IsReadOnly) return WorldMutationResult.Fail(WorldMutationErrorCode.ServerInternal, "魂肴子对象只读");
            string raw;
            if (!p.TryGetValue("activeFoods", out raw)) return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "缺少魂肴生效态");
            string value = (raw ?? "").Trim();
            if (value.Length > WorldFoodProfileRules.MaxActiveFoodsLength)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂肴生效态过长");
            if (value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂肴生效态含非法换行");
            food[WorldProfileFoodKeys.KeyActiveFoods] = value;
            return WorldMutationResult.Success();
        }

        private static WorldMutationResult ApplySetFoodCooldowns(IDictionary<string, string> food, IDictionary<string, string> p)
        {
            if (food == null) return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "缺少魂肴子对象");
            if (food.IsReadOnly) return WorldMutationResult.Fail(WorldMutationErrorCode.ServerInternal, "魂肴子对象只读");
            string json;
            p.TryGetValue("foodCooldownsJson", out json);
            Dictionary<string, string> map;
            string error;
            if (!WorldFoodProfileRules.TryBuildCooldownMap(json ?? "{}", out map, out error))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, error);
            var remove = new List<string>();
            foreach (KeyValuePair<string, string> kv in food)
            {
                if (WorldFoodProfileRules.IsCooldownKey(kv.Key)) remove.Add(kv.Key);
            }
            for (int i = 0; i < remove.Count; i++) food.Remove(remove[i]);
            for (int i = 0; i < WorldProfileFoodKeys.FixedKeys.Length; i++)
            {
                string key = WorldProfileFoodKeys.FixedKeys[i];
                if (!WorldFoodProfileRules.IsCooldownKey(key)) continue;
                food[key] = "";
            }
            foreach (KeyValuePair<string, string> kv in map)
            {
                if (string.IsNullOrEmpty(kv.Value)) continue;
                food[kv.Key] = kv.Value;
            }
            return WorldMutationResult.Success();
        }

        // ---------------- 成长路线批 B2：growth 子对象（当前路线 / 预设），强权威 ----------------

        /// <summary>清空当前路线（保留预设）：只改 growth_route 键；growth 缺省/只读时不动（旧 4/5 参调用行为不变）。</summary>
        private static void ClearGrowthRoute(IDictionary<string, string> growth)
        {
            if (growth == null || growth.IsReadOnly) return;
            growth[WorldProfileGrowthKeys.KeyRoute] = "";
        }

        /// <summary>
        /// OpSetGrowthRoute：校验 wuhunId 与 data.SoulId 一致 → route 串可解码（空串 = 清空）→
        /// 已获得槽（data.Skills 里 Slot==N 的记录）忽略客户端写入、保留现状（spec §2.4 服务器归一化）→ 写 growth_route。
        /// B5 · m1：**空串（纯清空）不校验 wuhunId 与当前武魂相等**（清空恒安全、幂等）。
        /// 失败一律不改 growth。
        /// </summary>
        private static WorldMutationResult ApplySetGrowthRoute(SoulSaveData data, IDictionary<string, string> growth,
                                                              IDictionary<string, string> p)
        {
            if (growth == null) return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "缺少成长路线子对象");
            if (growth.IsReadOnly) return WorldMutationResult.Fail(WorldMutationErrorCode.ServerInternal, "成长路线子对象只读");
            string routeRaw;
            if (!p.TryGetValue("route", out routeRaw) || routeRaw == null)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "缺少路线参数");
            routeRaw = routeRaw.Trim();
            // B5 · m1（2026-12-23）：纯清空（route=""）**不校验 wuhunId 与当前武魂相等** —— 清空恒安全、幂等。
            // 客机换魂/洗刷/觉醒后、强 ack 回来之前，本地乐观快照已清空路线；若此时又改预设，差量会推出一条
            // op21{wuhunId=旧武魂, route=""}（DeriveGrowthIntents 取 before 串的 wuhunId）。此前这里会因
            // data.SoulId 已变成新武魂而回 ParamInvalid ⇒ 整批回滚把同批的预设编辑一起吃掉（只有一条 reject 审计）。
            if (routeRaw.Length == 0)
            {
                growth[WorldProfileGrowthKeys.KeyRoute] = "";
                return WorldMutationResult.Success();
            }
            string wuhunId;
            if (!TryGetRequired(p, "wuhunId", out wuhunId))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "缺少武魂 id");
            string currentSoul = data.SoulId ?? "";
            if (currentSoul.Length == 0 || !string.Equals(wuhunId, currentSoul, StringComparison.Ordinal))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "路线与当前武魂不符");
            GrowthRouteState state;
            string error;
            if (!GrowthRouteCodec.TryDecodeRoute(routeRaw, out state, out error))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "成长路线不合法：" + (error ?? ""));
            if (!string.Equals(state.WuhunId ?? "", wuhunId, StringComparison.Ordinal))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "路线与当前武魂不符");

            // 已获得槽：忽略客户端写入、保留现状（status quo 取自现有 growth_route；现有串非法/属别武魂 ⇒ 当空）
            string existingWire = "";
            growth.TryGetValue(WorldProfileGrowthKeys.KeyRoute, out existingWire);
            GrowthRouteState existing;
            string existingError;
            if (!GrowthRouteCodec.TryDecodeRoute(existingWire ?? "", out existing, out existingError)
                || !string.Equals(existing.WuhunId ?? "", wuhunId, StringComparison.Ordinal))
            {
                existing = new GrowthRouteState();
            }
            if (data.Skills != null)
            {
                for (int i = 0; i < data.Skills.Count; i++)
                {
                    SkillRefRecord s = data.Skills[i];
                    if (s == null) continue;
                    if (!GrowthRouteRules.IsRouteSlot(s.Slot)) continue;
                    GrowthRouteRules.SetSlot(state.Slots, s.Slot, GrowthRouteRules.GetSlot(existing.Slots, s.Slot));
                }
            }
            string wire;
            string encodeError;
            if (!GrowthRouteCodec.TryEncodeRoute(state, out wire, out encodeError))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "成长路线不合法：" + (encodeError ?? ""));
            growth[WorldProfileGrowthKeys.KeyRoute] = wire ?? "";
            return WorldMutationResult.Success();
        }

        /// <summary>
        /// OpSetGrowthPreset：index 1..6 + entry 串（空串 = 清除该预设位；非空须可解码且 wuhunId 合法）→ 写 growth_preset_{index}。
        /// 预设可属任意武魂（预设自带 wuhunId，spec §2.5/§2.6）。失败一律不改 growth。
        /// </summary>
        private static WorldMutationResult ApplySetGrowthPreset(IDictionary<string, string> growth, IDictionary<string, string> p)
        {
            if (growth == null) return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "缺少成长路线子对象");
            if (growth.IsReadOnly) return WorldMutationResult.Fail(WorldMutationErrorCode.ServerInternal, "成长路线子对象只读");
            int index;
            bool present;
            if (!TryReadInt(p, "index", true, out index, out present) || !present
                || index < 1 || index > GrowthRouteRules.MaxPresets)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "预设编号超出范围");
            string raw;
            if (!p.TryGetValue("entry", out raw) || raw == null)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "缺少预设内容参数");
            string entryWire = raw.Trim();
            string key = WorldProfileGrowthKeys.PresetKey(index);
            if (entryWire.Length == 0)
            {
                growth[key] = "";
                return WorldMutationResult.Success();
            }
            GrowthRoutePreset preset;
            string error;
            if (!GrowthRouteCodec.TryDecodePreset(entryWire, out preset, out error))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "预设不合法：" + (error ?? ""));
            if (string.IsNullOrEmpty(preset.WuhunId) || !GrowthRouteRules.IsValidWuhunId(preset.WuhunId))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "预设缺少武魂 id");
            string wire;
            string encodeError;
            if (!GrowthRouteCodec.TryEncodePreset(preset, out wire, out encodeError))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "预设不合法：" + (encodeError ?? ""));
            growth[key] = wire ?? "";
            return WorldMutationResult.Success();
        }

        // ---------------- B9 受控扩展：Mastery / Overlay / RemoveRing ----------------

        private static WorldMutationResult ApplySetMastery(SoulSaveData data, IDictionary<string, string> p)
        {
            string raw;
            if (!p.TryGetValue("mastery", out raw) || string.IsNullOrEmpty(raw))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "缺少契合度");
            float value;
            if (!float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                || float.IsNaN(value) || float.IsInfinity(value) || value < 0f || value > 100f)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "契合度超出允许范围");
            data.Mastery = value;
            return WorldMutationResult.Success();
        }

        private static WorldMutationResult ApplySetPresentationOverlay(SoulSaveData data, IDictionary<string, string> p)
        {
            string raw;
            if (!p.TryGetValue("overlay", out raw))
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "缺少演出覆盖层");
            string text = raw ?? "";
            if (text.Length > 16384)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "演出覆盖层过长");
            data.PresentationOverlayText = text;
            return WorldMutationResult.Success();
        }

        private static WorldMutationResult ApplyRemoveRing(SoulSaveData data, IDictionary<string, string> p,
                                                           WorldMutationLimits limits, int maxSlots)
        {
            int slot;
            bool present;
            if (!TryReadInt(p, "slot", true, out slot, out present) || !present || slot < 1 || slot > maxSlots)
                return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "魂环槽位超出范围");
            List<AbsorbedRingRecord> rings = data.Rings;
            if (rings == null) return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "目标魂环槽没有魂环");
            int index = -1;
            for (int i = 0; i < rings.Count; i++)
            {
                if (rings[i] != null && rings[i].Slot == slot) { index = i; break; }
            }
            if (index < 0) return WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "目标魂环槽没有魂环");
            rings.RemoveAt(index);
            int remaining = 0;
            for (int i = 0; i < rings.Count; i++) if (rings[i] != null) remaining++;
            int levelCap = SoulProgression.LevelCap(remaining, limits.MaxLevel);
            if (data.Level > levelCap)
            {
                data.Level = levelCap;
                data.Exp = 0f;
            }
            return WorldMutationResult.Success();
        }
    }
}
