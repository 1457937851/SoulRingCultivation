using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // F13 伤害数字分色（大反馈批 12 项修复堆叠链 · 第 8 项，2026-12-17 尘批准全按推荐）
    // 依据：.scratch/mp-bugs-2026-12-17/issues/23-damage-colors.md（原版飘字机制 / Hook 点 / 判色 / 雷色 / 口径 B）
    //
    // 调用链（每一步都反编译核过，E:/tools/dd-tmp/d23/DamageText.cs / ZRoutedRpc.cs）：
    //   Character.ApplyDamage(hit)                        ← 补丁 A Prefix（Priority.Low）快照 hit.m_damage
    //     └ DamageText.ShowText(...)                      （原版，不动）
    //         └ InvokeRoutedRPC(0L,"RPC_DamageText",pkg)  本机同步派发（HandleRoutedRPC 在同步栈内）
    //             └ RPC_DamageText → AddInworldText        原版先按 TextType/mySelf 涂色
    //                 └ 补丁 B Postfix                     仅当当前色是原版白时，把刚加那条文字的 RGB 改成元素色
    //     └ ApplyDamage 返回 → 补丁 A Postfix 清上下文
    //
    // 硬约束（逐条对应诊断单）：
    //   - 不改 CombatPatches.cs 既有 PatchCombatApplyDamage / PatchCombatAttackScale 任何逻辑（新类只读快照）。
    //   - 补丁 A 用 [HarmonyPriority(Priority.Low)]（200）排既有 Normal（400）之后 ⇒ 读到护盾吸收/死志护印改完的分布。
    //   - 口径 B：只染原版白（DamageNumberColorRules.IsVanillaWhite）；自伤红 / 弱点黄 / 抗性·免疫灰 / "0" 灰原样保留。
    //   - 只改 RGB（alpha 保持当前值，淡出由原版 UpdateWorldTexts 每帧只改 a）；不改原版 Logic / RPC 载荷 / 血量。
    //   - 无上下文（树/矿/建筑直调 ShowText、或远端 RPC 到达本端）⇒ HasPending=false 直接早退，零行为。
    //   - 所有 catch 必须写日志（DouluoPlugin.Log.LogWarning）⇒ 零空 catch / 沉默 catch，不顶破 Gate b catch 基线。
    //   - 未新增 RPC / 未改协议：多人全端同步=登记债（需新 RPC 换包），本批不做；单机版受害者 owner 端分色。
    // ============================================================================================

    // 补丁 A：Character.ApplyDamage Prefix（快照 hit.m_damage）＋ Postfix（清上下文）。
    // [ThreadStatic] + s_depth 嵌套计数照抄 CombatPatches.cs 的 PatchCombatArmorBreakCapture 模板（防嵌套误清）。
    [HarmonyPatch(typeof(Character), "ApplyDamage")]
    public static class PatchDdDamageColorCapture
    {
        [ThreadStatic] private static float s_physical;
        [ThreadStatic] private static float s_fire;
        [ThreadStatic] private static float s_frost;
        [ThreadStatic] private static float s_lightning;
        [ThreadStatic] private static float s_poison;
        [ThreadStatic] private static float s_spirit;
        [ThreadStatic] private static bool s_hasPending;
        [ThreadStatic] private static int s_depth;

        internal static bool HasPending
        {
            get { return s_hasPending; }
        }

        internal static DamageNumberTint ResolvePending()
        {
            return DamageNumberColorRules.Resolve(s_physical, s_fire, s_frost, s_lightning, s_poison, s_spirit);
        }

        internal static void Consume()
        {
            s_hasPending = false;
            s_physical = 0f;
            s_fire = 0f;
            s_frost = 0f;
            s_lightning = 0f;
            s_poison = 0f;
            s_spirit = 0f;
        }

        // Priority.Low(200) 排在既有 PatchCombatApplyDamage.Prefix（Normal=400）之后：
        // Harmony 2 里数值越大越先跑。只读快照，不写 hit、不写血量。
        [HarmonyPriority(Priority.Low)]
        private static void Prefix(Character __instance, HitData hit)
        {
            try
            {
                s_depth++;
                if (hit == null) return;
                HitData.DamageTypes d = hit.m_damage;
                // 物理合计 = 通用 m_damage + 四物理 + 两工具分量（与诊断单 §2.1 第 1 条一致）。
                s_physical = d.m_damage + d.m_blunt + d.m_slash + d.m_pierce + d.m_chop + d.m_pickaxe;
                s_fire = d.m_fire;
                s_frost = d.m_frost;
                s_lightning = d.m_lightning;
                s_poison = d.m_poison;
                s_spirit = d.m_spirit;
                s_hasPending = true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[DamageColor] capture failed: " + e.Message);
            }
        }

        private static void Postfix()
        {
            try
            {
                if (s_depth > 0) s_depth--;
                if (s_depth > 0) return;
                s_depth = 0;
                Consume(); // 原版 totalDamage2<=0.1 / showDamageText=false 提前 return 不经过 ShowText，这里兜底收尾
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[DamageColor] release failed: " + e.Message);
            }
        }
    }

    // 补丁 B：DamageText.AddInworldText（private 唯一重载，DamageText.cs:98）Postfix。
    // 反射 m_worldTexts（private List<WorldTextInstance>）取刚加的一条，再取 WorldTextInstance.m_textField（public TMP_Text）。
    // 先记录加之前 Count，Postfix 只有 Count == 旧值+1 才说明真的新增了文字（text=="0" 且 Count>200 时原版不新增）。
    [HarmonyPatch(typeof(DamageText), "AddInworldText")]
    public static class PatchDdDamageColorApply
    {
        private static readonly FieldInfo s_worldTextsField = AccessTools.Field(typeof(DamageText), "m_worldTexts");
        private static FieldInfo s_textFieldField;

        private static void Prefix(DamageText __instance, out int __state)
        {
            __state = -1;
            try
            {
                if (__instance == null || s_worldTextsField == null) return;
                IList list = s_worldTextsField.GetValue(__instance) as IList;
                if (list == null) return;
                __state = list.Count;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[DamageColor] count failed: " + e.Message);
            }
        }

        private static void Postfix(DamageText __instance, int __state)
        {
            try
            {
                // 绝大多数飘字（治疗/格挡/Bonus/树矿建筑/远端 RPC）无本机 ApplyDamage 上下文 ⇒ 这一步就早退。
                if (!PatchDdDamageColorCapture.HasPending) return;
                // cfg 开关（BindLocal 本地键）：关 = 全部原版原色直通。
                if (DouluoPlugin.CfgDamageNumberColor != null && !DouluoPlugin.CfgDamageNumberColor.Value) return;
                if (__instance == null || __state < 0 || s_worldTextsField == null) return;
                IList list = s_worldTextsField.GetValue(__instance) as IList;
                if (list == null) return;
                if (list.Count != __state + 1)
                {
                    PatchDdDamageColorCapture.Consume(); // 原版没新增（如 "0" 且列表已超 200）⇒ 不染
                    return;
                }
                object item = list[list.Count - 1];
                if (item == null)
                {
                    PatchDdDamageColorCapture.Consume();
                    return;
                }
                FieldInfo tf = s_textFieldField;
                if (tf == null || tf.DeclaringType != item.GetType())
                {
                    tf = item.GetType().GetField("m_textField", BindingFlags.Public | BindingFlags.Instance);
                    s_textFieldField = tf;
                }
                if (tf == null)
                {
                    PatchDdDamageColorCapture.Consume();
                    return;
                }
                TMP_Text textField = tf.GetValue(item) as TMP_Text;
                if (textField == null)
                {
                    PatchDdDamageColorCapture.Consume();
                    return;
                }
                Color current = textField.color;
                // 口径 B：只染原版白。自伤红 (1,0,0) / 弱点黄 (1,1,0) / 抗性·免疫灰 (0.6,0.6,0.6) / "0" 灰 (0.5,0.5,0.5)
                // 都不是原版白 ⇒ 原样保留并消费上下文。
                if (!DamageNumberColorRules.IsVanillaWhite(current.r, current.g, current.b))
                {
                    PatchDdDamageColorCapture.Consume();
                    return;
                }
                DamageNumberTint tint = PatchDdDamageColorCapture.ResolvePending();
                if (tint != DamageNumberTint.Physical)
                {
                    int rgb = DamageNumberColorRules.Rgb(tint);
                    // 只改 RGB，alpha 原样带回（淡出由原版 UpdateWorldTexts 每帧只写 color.a 管，互不打架）。
                    textField.color = new Color(
                        DamageNumberColorRules.Red(rgb),
                        DamageNumberColorRules.Green(rgb),
                        DamageNumberColorRules.Blue(rgb),
                        current.a);
                }
                PatchDdDamageColorCapture.Consume(); // 同一笔伤害只染一条
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[DamageColor] apply failed: " + e.Message);
            }
        }
    }
}
