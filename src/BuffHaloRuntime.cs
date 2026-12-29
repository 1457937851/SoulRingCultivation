using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // G8 自身增益常驻光环（伤害范围可视化波次 §5-G8）——渲染层：对账式 reconciler（reconciler，不在施放入口 spawn）。
    //
    // 设计红线（每条都有对应的 xUnit 负向锁，见 tests/BuffHaloTests.cs）：
    //   ① 时长唯一权威 = SoulState.Ledger（StatusLedger）。本文件**不建计时器、不自持 TTL、不做
    //      GetHudEntries 轮询**：每拍只做「查账本 → 对账单例 GO」这一件事。账本被 dd_buffclear /
    //      退世界 / 到期剔除清空后，光环自然熄灯（不靠任何本地倒计时兜底）。
    //   ② 单例 GO 帽 1：可见性切换用 SetActive，**不 Destroy/重建**（避免每次施法都新建网格与材质）；
    //      只有 ResetOnExitWorld（退世界）才真销毁。
    //   ③ 三闸 + cfg（判定全部在 Core 的 BuffHaloRules.ShouldShow，本文件只喂入参）：
    //      count == 0 / player.IsDead() / Time.time < soul.TrueBodyUntil（真身期抑制）/ cfg 关。
    //      **死亡闸必须在视觉层**：`skill:` 账本条目死亡不清（PassiveRuntime 只撤 passive/form 系），
    //      顺手清账本会砍掉增益剩余时长 = 改玩法 —— 本文件对账本只读不写。
    //   ④ 纯视觉：零碰撞体、零 ZDO/ZNetView、零 RPC、零结算、零新存档键。不碰 SkillPrimitiveComponents /
    //      SoulSkillFx（G2 文件面），也不复用 DdNovaRing（那是「一次性爆发环」，带独立生命周期计时，
    //      用来做常驻会与本帧的对账模型打架）。
    //   ⑤ 材质纪律：ProcAssets.GetGlowMaterial 每次调用都 new Material，必须显式 Destroy；
    //      单例 GO 只在**颜色（元素）变化**时换材质并销毁旧的，绝不每拍换材质。
    //
    // 颜色来源（规格书唯一外借信息）：账本条目不含色 ⇒ 从「施放该增益的魂技」上借
    //   LearnedSkill.Element → SkillProjectiles.ElementColor。只在光环由灭转亮的上升沿解析一次
    //  （ParseLearned 会分配 List，禁放进 6.7Hz 每拍路径）；解析不到（读不到魂技表 / 增益来自队友）
    //   就回落 SkillProjectiles.ElementColor("") 的中性色，不影响可见性。
    // ============================================================================================
    internal static class BuffHaloRuntime
    {
        // 单例 GO（世界空间，非 DontDestroyOnLoad：换场景/退世界随场景销毁，静态引用由 Unity 的
        // 「已销毁对象 == null」语义兜住；退世界另有一次显式清理由 DouluoDalu.Update 的 !inWorld 分支调用）
        private static GameObject s_haloGo;
        private static MeshRenderer s_haloRenderer;
        private static Material s_haloMat;

        // 视觉平滑状态（不是计时器：不参与任何「多久后熄灭」的判定）
        private static float s_alpha;
        private static float s_peakRemaining;   // 本次亮灯期间观测到的最大剩余秒数 = 满长估计（纯显示用）
        private static string s_element = "";   // 当前亮灯对应的元素键（空 = 中性色）
        private static string s_materialElement; // 当前材质实例承载的元素键（与 s_element 不同才换材质）
        private static bool s_lit;              // 上一拍是否处于「应亮」态（用于检测 0→>0 上升沿）
        private static bool s_warned;           // 一次性告警闩：首次异常告警，之后静默（禁 6.7Hz 刷屏）

        /// <summary>
        /// 每 0.15s 节拍（与 StatusRuntimeAdapter.Tick 同块同源）对账一次。异常不外溢：
        /// 纯视觉坏了不许带塌 HUD 那一整块（对齐 ShieldBarOverlay 的「失败仅告警不阻断」口径）。
        /// </summary>
        public static void Tick(Player player, SoulState soul)
        {
            try
            {
                TickCore(player, soul);
            }
            catch (Exception e)
            {
                if (!s_warned)
                {
                    s_warned = true;
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[BuffHalo] tick failed: " + e.Message);
                }
            }
        }

        private static void TickCore(Player player, SoulState soul)
        {
            if (player == null || soul == null)
            {
                FadeOutAndForget();
                return;
            }

            float now = Time.time;
            // cfg 未绑定（早期启动/异常）时回退到 Core 出厂默认单源（现为「关」，BuffHaloRules.CfgDefaultShowHalo）：
            // 与绑定行同源，禁在本写一份字面量（否则翻默认要改两处 + 这处最容易漏）。
            bool cfgEnabled = DouluoPlugin.CfgBuffHalo == null
                ? BuffHaloRules.CfgDefaultShowHalo
                : DouluoPlugin.CfgBuffHalo.Value;

            // ---- 唯一数据源：账本（两个助手内部都先 Tick(now) 自洽，过期条目已剔除）----
            int count = soul.Ledger.CountActive(BuffHaloRules.SelfBuffSourcePrefix, now);
            float expiresAt;
            bool hasWindow = soul.Ledger.TryMaxExpiresAt(BuffHaloRules.SelfBuffSourcePrefix, now, out expiresAt);
            bool trueBodyActive = now < soul.TrueBodyUntil;

            bool show = hasWindow && BuffHaloRules.ShouldShow(count, player.IsDead(), trueBodyActive, cfgEnabled);

            if (show && !s_lit)
            {
                // 上升沿：解析一次元素色（ParseLearned 有分配，禁进每拍）
                s_element = ResolveElement(soul, now);
                s_peakRemaining = 0f;
                s_alpha = 0f;
            }
            s_lit = show;

            float target = 0f;
            if (show)
            {
                float remaining = Mathf.Max(0f, expiresAt - now);
                if (remaining > s_peakRemaining) s_peakRemaining = remaining;
                target = BuffHaloRules.AlphaFor(remaining, s_peakRemaining);
            }

            // 推进量用**对账节拍**（0.15s）而不是 Time.deltaTime：本函数每 0.15s 才被调一次，
            // Time.deltaTime 只是上一帧的帧时长（~0.016s），拿它推进会让淡入淡出慢 ~9 倍。
            float fadeSec = target > s_alpha ? BuffHaloRules.FadeInSec : BuffHaloRules.FadeOutSec;
            s_alpha = BuffHaloRules.Approach(s_alpha, target, BuffHaloRules.TickIntervalSeconds, fadeSec);

            if (s_alpha <= BuffHaloRules.AlphaEpsilon)
            {
                s_alpha = 0f;
                s_peakRemaining = 0f;
                SetVisible(false);
                return;
            }

            EnsureHalo();
            if (s_haloGo == null) return;

            // 位置跟随 caster 脚下（每 0.15s 一次；奔跑时最多 0.15s 的滞后，纯视觉可接受）
            Transform t = player.transform;
            s_haloGo.transform.position = t.position + Vector3.up * BuffHaloRules.HaloHeightMeters;
            float r = BuffHaloRules.HaloRadiusMeters;
            s_haloGo.transform.localScale = new Vector3(r, r, r);
            SetVisible(true);
            ApplyTint();
        }

        /// <summary>退场：继续走淡出曲线但不再跟随（玩家的死亡/真身/账本清空都走这里），
        /// 直到 alpha 归零后隐藏 —— 避免「啪一下消失」的硬切。</summary>
        private static void FadeOutAndForget()
        {
            s_lit = false;
            s_alpha = BuffHaloRules.Approach(s_alpha, 0f, BuffHaloRules.TickIntervalSeconds, BuffHaloRules.FadeOutSec);
            if (s_alpha <= BuffHaloRules.AlphaEpsilon)
            {
                s_alpha = 0f;
                s_peakRemaining = 0f;
                SetVisible(false);
                return;
            }
            ApplyTint();
        }

        /// <summary>
        /// 解析「当前点亮的是哪个元素的增益」：按魂技顺序找第一个「元素非空 且 该魂技在账本里有在期条目」
        /// 的魂技，取其元素键。找不到返回空串（中性色）。只在上升沿调用一次。
        /// </summary>
        private static string ResolveElement(SoulState soul, float now)
        {
            try
            {
                string csv = soul != null ? soul.LearnedSkills : null;
                if (string.IsNullOrEmpty(csv)) return "";
                List<LearnedSkill> learned = SkillSystem.ParseLearned(csv);
                if (learned == null) return "";
                for (int i = 0; i < learned.Count; i++)
                {
                    LearnedSkill skill = learned[i];
                    if (skill == null || string.IsNullOrEmpty(skill.Element) || string.IsNullOrEmpty(skill.SkillId)) continue;
                    // 该魂技自己的增益前缀（SourceKey 形如 "skill:<id>:<wireStat>"），命中即在期
                    string prefix = BuffHaloRules.SelfBuffSourcePrefix + skill.SkillId + ":";
                    if (soul.Ledger.CountActive(prefix, now) > 0) return skill.Element;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[BuffHalo] resolve element failed: " + e.Message);
            }
            return "";
        }

        /// <summary>幂等建单例（帽 1）：已存在只做元素色变更判定。</summary>
        private static void EnsureHalo()
        {
            string elementKey = s_element ?? "";
            if (s_haloGo != null)
            {
                if (!string.Equals(s_materialElement, elementKey, StringComparison.Ordinal))
                {
                    // 元素变化：换新材质并销毁旧实例（GetGlowMaterial 每次 new Material）
                    SwapMaterial(elementKey);
                }
                return;
            }

            s_haloGo = new GameObject("dd_buff_halo");
            var filter = s_haloGo.AddComponent<MeshFilter>();
            filter.sharedMesh = ProcAssets.GetOrCreateUnitTorusMesh(); // 单位圆环（网格半径 1）→ localScale 即世界半径
            s_haloRenderer = s_haloGo.AddComponent<MeshRenderer>();
            s_haloRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            s_haloRenderer.receiveShadows = false;
            s_materialElement = null;
            SwapMaterial(elementKey);
            SetVisible(false);
        }

        /// <summary>换材质（旧的显式 Destroy）。色值由 <see cref="ApplyTint"/> 每拍写 alpha，这里只定底色。</summary>
        private static void SwapMaterial(string elementKey)
        {
            Material old = s_haloMat;
            s_haloMat = ProcAssets.GetGlowMaterial(BaseColor(elementKey));
            if (s_haloRenderer != null) s_haloRenderer.sharedMaterial = s_haloMat;
            s_materialElement = elementKey;
            if (old != null) UnityEngine.Object.Destroy(old);
        }

        private static Color BaseColor(string elementKey)
        {
            Color c = SkillProjectiles.ElementColor(elementKey);
            c.a = 1f;
            return c;
        }

        /// <summary>每拍写一次颜色 alpha（材质实例复用，不新建）。</summary>
        private static void ApplyTint()
        {
            if (s_haloMat == null) return;
            Color c = BaseColor(s_element ?? "");
            c.a = s_alpha;
            ProcAssets.SetMaterialColor(s_haloMat, c);
        }

        private static void SetVisible(bool visible)
        {
            if (s_haloGo == null) return;
            if (s_haloGo.activeSelf != visible) s_haloGo.SetActive(visible);
        }

        /// <summary>退世界清理（DouluoDalu.Update 的 !inWorld 分支、Ledger.Clear 之后调用）：销毁单例与实例材质并清空全部视觉状态。</summary>
        public static void ResetOnExitWorld()
        {
            if (s_haloMat != null)
            {
                UnityEngine.Object.Destroy(s_haloMat);
                s_haloMat = null;
            }
            if (s_haloGo != null)
            {
                UnityEngine.Object.Destroy(s_haloGo);
                s_haloGo = null;
            }
            s_haloRenderer = null;
            s_alpha = 0f;
            s_peakRemaining = 0f;
            s_element = "";
            s_materialElement = null;
            s_lit = false;
            s_warned = false;
        }
    }
}
