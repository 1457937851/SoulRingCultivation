using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 魂骨派生被动的宿主接线（2026-12-30 尘拍板：① 魂骨 5% 自带被动；② 同源 3 件套）。
    ///
    /// <para>纯规则全在 Core <see cref="BonePassiveRules"/>；本类只做三件「只有宿主能做的事」：
    /// ① 枚举被动定义表（<c>PassiveRuntime.AllPassiveRows</c>）；② 用运行期 prefab 的 <c>Character.m_name</c>
    /// 建「<c>$enemy_xxx</c> token → 武魂 id」反查表（离线拿不到原版 prefab 的真实 token，只能运行期读）；
    /// ③ 把授权写进账本（前缀 <c>bone:passive:</c>，先清后写）。</para>
    ///
    /// <para>触发时机：<c>SoulState.RefreshBoneBonus</c>（融合 / 剥离 / 读档 / dd_* 全走它）与
    /// <c>PassiveRuntime.Refresh</c>（死亡重生 / 退世界重进 / 换魂）。写账本幂等（先清后写），两处重复调用无害。</para>
    /// </summary>
    public static class BonePassiveRuntime
    {
        // 运行期反查表：原版怪物 m_name token（如 "$enemy_greyling"）→ 武魂 id（如 "B09"）。
        // null = 还没建（ZNetScene 未就绪）；建成功后保留到进程结束（token 是静态文本，不随世界变）。
        private static Dictionary<string, string> s_tokenToSoulId;

        /// <summary>
        /// 2026-12-30 第二批拍板：把魂骨派生被动里**非常驻账本通道**的行（conditional / event / aura / 带 scope_tag）
        /// 追加进 <c>PassiveRuntime.GetEntries</c> 的 entries 链路（由现有条件/事件/光环/流派评估器消费）。
        /// 常驻行不进 entries（只在 <c>bone:passive:</c> 账本里算一次，防双算）。
        /// 绝不抛 —— 异常只打 Warning。
        /// </summary>
        public static void AppendEntries(SoulState soul, List<PassiveSkillEntry> target)
        {
            if (soul == null || target == null) return;
            try
            {
                var bones = SoulBone.Parse(soul.Bones);
                if (!AnyBoneMarked(bones)) return;
                EnsureTokenMap();
                var allPool = BonePassiveRules.EligiblePool(PassiveRuntime.AllPassiveRows(), "");
                var grants = BonePassiveRules.CollectGrants(bones, allPool, WuhunPoolForSource, ResolveRow);
                var entries = BonePassiveRules.BuildRuntimeEntries(grants);
                for (int i = 0; i < entries.Count; i++) target.Add(entries[i]);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[BonePassive] append entries failed: " + e.Message);
            }
        }

        /// <summary>
        /// 当前装备态的同源达标组（UI / tooltip 共用；判据同 <see cref="BonePassiveRules.EvaluateSameSource"/>）。
        /// 永不返回 null；异常只打 Warning 并返回空表。
        /// </summary>
        public static List<BoneSourceGroup> EvaluateEquippedSameSource(SoulState soul)
        {
            if (soul == null) return new List<BoneSourceGroup>();
            try
            {
                var bones = SoulBone.Parse(soul.Bones);
                EnsureTokenMap();
                var allPool = BonePassiveRules.EligiblePool(PassiveRuntime.AllPassiveRows(), "");
                return BonePassiveRules.EvaluateSameSource(bones, allPool, WuhunPoolForSource);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[BonePassive] evaluate same-source failed: " + e.Message);
                return new List<BoneSourceGroup>();
            }
        }

        /// <summary>来源 token → 展示名（能本地化就用 <c>Localization.instance.Localize</c> 的译名，否则去掉 $ 的 token）。</summary>
        public static string ResolveSourceDisplayName(string sourceToken)
        {
            if (string.IsNullOrEmpty(sourceToken)) return "";
            string loc = null;
            try
            {
                var inst = Localization.instance;
                if (inst != null) loc = inst.Localize(sourceToken);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[BonePassive] resolve source display name failed token=" + sourceToken + ": " + e.Message);
                loc = null;
            }
            return BonePassiveText.SourceDisplayName(sourceToken, delegate (string t) { return loc ?? t; });
        }

        private static bool AnyBoneMarked(List<BoneEntry> bones)
        {
            if (bones == null) return false;
            for (int i = 0; i < bones.Count; i++)
            {
                var b = bones[i];
                if (b == null) continue;
                if (!string.IsNullOrEmpty(b.Passive) || !string.IsNullOrEmpty(b.Source)) return true;
            }
            return false;
        }

        /// <summary>按当前装备态魂骨重算骨被动并重写账本（先清后写）。无任何 Source/Passive 标记时只清不留。
        /// 绝不抛 —— 异常只打 Warning（骨被动失败不能拖垮融合/换装链路）。
        /// </summary>
        public static void Sync(SoulState soul)
        {
            if (soul == null || soul.Ledger == null) return;
            try
            {
                var bones = SoulBone.Parse(soul.Bones);
                if (!AnyBoneMarked(bones))
                {
                    // 旧魂骨 / 卸光魂骨：账本里不能留残条（卸下即失效）
                    soul.Ledger.RemoveBySourcePrefix(BonePassiveRules.LedgerSourcePrefix);
                    return;
                }

                EnsureTokenMap();
                var allPool = BonePassiveRules.EligiblePool(PassiveRuntime.AllPassiveRows(), "");
                var grants = BonePassiveRules.CollectGrants(bones, allPool, WuhunPoolForSource, ResolveRow);
                var ctx = PassiveRuntime.BuildContext(Player.m_localPlayer, soul, isTrueBodyActive: false);
                BonePassiveRules.ApplyToLedger(soul.Ledger, grants, ctx, Time.time, soul.SoulName);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[BonePassive] sync failed: " + e.Message);
            }
        }

        /// <summary>按被动 skill_id 取定义行（取不到返回 null，CollectGrants 会自动跳过该条）。</summary>
        private static PassiveSkillRowV2 ResolveRow(string skillId)
        {
            PassiveSkillRowV2 row;
            return PassiveRuntime.TryGetRow(skillId, out row) ? row : null;
        }

        /// <summary>来源 token → 该武魂的可用被动池（查不到对应武魂 ⇒ null，CollectGrants 回落全被动池）。</summary>
        private static IReadOnlyList<PassiveSkillRowV2> WuhunPoolForSource(string sourceToken)
        {
            string soulId;
            if (!TryResolveWuhunForSource(sourceToken, out soulId)) return null;
            return BonePassiveRules.EligiblePool(PassiveRuntime.AllPassiveRows(), soulId);
        }

        /// <summary>
        /// 来源 token（<c>dd_bone_src</c>，= 怪物 <c>m_name</c>）→ 武魂 id；查不到返回 false（调用方回落全被动池）。
        /// 反查表由 <see cref="EnsureTokenMap"/> 在进世界后按「武魂 → prefab（BeastFormRules.SpiritPrefab）→
        /// 预制体 Character.m_name」逐个实读得来（不猜 token 拼法：Golem、Charred_Melee 这类 prefab 名与 token 不同名）。
        /// </summary>
        public static bool TryResolveWuhunForSource(string sourceToken, out string soulId)
        {
            soulId = "";
            if (string.IsNullOrEmpty(sourceToken)) return false;
            EnsureTokenMap();
            if (s_tokenToSoulId == null) return false;
            return s_tokenToSoulId.TryGetValue(sourceToken, out soulId);
        }

        /// <summary>
        /// 建/续建 token→武魂 反查表（36 只 B/S 武魂；W 系器武魂没有怪物 prefab，不参与）。
        /// 进世界前（ZNetScene.instance == null）或一个 prefab 都取不到 ⇒ 不建（下次再试），不锁死空表。
        /// </summary>
        private static void EnsureTokenMap()
        {
            if (s_tokenToSoulId != null) return;
            var scene = ZNetScene.instance;
            if (scene == null) return;
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var ids = BeastSpeciesTraitRules.AllSoulIds;
            for (int i = 0; i < ids.Count; i++)
            {
                string prefabName = BeastFormRules.SpiritPrefab(ids[i]);
                if (string.IsNullOrEmpty(prefabName)) continue;
                GameObject go = null;
                try { go = scene.GetPrefab(prefabName); }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[BonePassive] prefab lookup failed prefab=" + prefabName + ": " + e.Message);
                    go = null;
                }
                if (go == null) continue;
                var ch = go.GetComponent<Character>();
                if (ch == null || string.IsNullOrEmpty(ch.m_name)) continue;
                map[ch.m_name] = ids[i];
            }
            if (map.Count == 0) return;
            s_tokenToSoulId = map;
            if (DouluoPlugin.Log != null)
                DouluoPlugin.Log.LogInfo("[BonePassive] token→武魂 反查表已建（" + map.Count + " 只）");
        }

        /// <summary>退世界清理（仅诊断用；反查表本身不依赖世界实例，保留不影响正确性）。
        /// 当前无调用点 —— 保留给将来「换包/热更 prefab」时清表用。</summary>
        public static void ResetTokenMap()
        {
            s_tokenToSoulId = null;
        }
    }
}
