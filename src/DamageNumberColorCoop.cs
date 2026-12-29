using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 伤害数字分色 · 多人全端同步（保底版乙）——宿主侧（Unity / Harmony）。
    // 依据：.scratch/mp-damage-color-coop/spec-damage-color-coop.md（r2 修订版）。
    //
    // 一句话：结算端照常发原版 RPC_DamageText（零改动），**额外**广播一条新 mod RPC「DdDamageNumberTint」
    // 带这一笔的主元素色号 + 配对键；队友端收到原版飘字后记一条「等待染色」，配对到色号就只改 RGB。
    // 严禁额外生成第二条飘字（本文件不调用任何生成飘字的原版方法）。
    //
    // 既有 F13 文件 src/DamageNumberColorPatches.cs（补丁 A 快照 / 补丁 B 本机直染）**一行不动**：
    //   本机路径保持 1.1.1/1.2.0 已端内验收过的行为；联机远端才需要配对（见下两个补丁 + Runtime）。
    //
    // 时序（为什么补丁 D 必须「Prefix 快照 + Postfix 发包」，spec §3.3 阻断 1 的修法）：
    //   ApplyDamage Prefix（补丁 A）→ HasPending=true
    //     → ShowText(TextType,Vector3,string,bool)            ← 补丁 D Prefix：此刻 HasPending 仍 true ⇒ 快照进 __state
    //         → InvokeRoutedRPC("RPC_DamageText") 本机同步派发 → RPC_DamageText → AddInworldText
    //             → 补丁 B Postfix 染本机那条并 Consume() ⇒ **HasPending 变 false**
    //     → ShowText 方法体返回                               ← 补丁 D Postfix：只拿 __state 快照发包，绝不重读 HasPending
    //   ⇒ 若在 Postfix 里读 HasPending / ResolvePending() 会恒为空、一包都发不出去。
    //
    // 互斥（本机飘字绝不进远端等待队列，且不依赖两个 Postfix 谁先跑）：
    //   - 补丁 C 的 Prefix 把当时 HasPending 的值快照进 __state.HadContext；Postfix 只看快照、不读 live 值。
    //   - 自己发出的色号包经本机同步派发回本端时，处理器第一句 sender == ZNet.GetUID() 直接丢。
    //   - 单机（GetPeerConnections() <= 0）⇒ 补丁 D 不发（ShouldSend hasPeers=false）、补丁 C 不记（Postfix 早退）。
    //
    // 异常纪律：所有 catch (Exception e) 都写 DouluoPlugin.Log.LogWarning（零空 catch / 沉默 catch，Gate b 基线不动）。
    // ============================================================================================

    /// <summary>
    /// 补丁 D（发送端）：原版 <c>DamageText.ShowText(TextType, Vector3, string, bool)</c> 是原版唯一
    /// <c>RPC_DamageText</c> 发包点（另两个重载都转调它）。只挂这一个 ⇒ 每笔 ShowText 恰好一次 Prefix + 一次 Postfix。
    /// Prefix 做全部判定并快照；Postfix 只把快照包发出去。
    /// </summary>
    [HarmonyPatch(typeof(DamageText), "ShowText",
        new[] { typeof(DamageText.TextType), typeof(Vector3), typeof(string), typeof(bool) })]
    public static class PatchDdDamageColorCoopSend
    {
        // Harmony __state：每次调用各一份（不用 ThreadStatic；嵌套/重入也安全）。
        private struct SendState
        {
            public bool Valid;
            public int Tint;      // (int)DamageNumberTint，1..5
            public int TextType;  // (int)DamageText.TextType，0..7
            public float X, Y, Z; // pos 原值（与发给原版 RPC_DamageText 的 pos 同源同值）
            public string Text;   // 原版 ToString("0.#", Invariant) 出来的串
        }

        // ★ Prefix：在方法体之前取上下文（此时 HasPending 仍为 true、补丁 B 的 Consume 还没发生）。
        private static void Prefix(DamageText.TextType type, Vector3 pos, string text, out SendState __state)
        {
            __state = default(SendState); // Valid = false（默认不发）
            try
            {
                // ① 无本机 ApplyDamage 上下文（树/矿/建筑/治疗/格挡/Bonus/TooHard 或不是结算端）⇒ 零行为
                if (!PatchDdDamageColorCapture.HasPending) return;
                // ② cfg 开关（BindLocal 本地键）：关 ⇒ 不发（本端不发新 RPC）
                if (DouluoPlugin.CfgDamageNumberColor != null && !DouluoPlugin.CfgDamageNumberColor.Value) return;
                DamageNumberTint tint = PatchDdDamageColorCapture.ResolvePending();
                // ③ 单机门：没有任何就绪的 peer 连接 ⇒ 一个包都不发（单机零包、零新行为）
                bool hasPeers = ZNet.instance != null && ZNet.instance.GetPeerConnections() > 0;
                int textType = (int)type;
                // ④ 统一校验（色号必 1..5：物理白 0 不发；TextType 0..7；text 非空 ≤ 64；hasPeers）
                if (!DamageNumberColorCoopRules.ShouldSend(true, true, hasPeers, (int)tint, textType, text)) return;
                __state = new SendState
                {
                    Valid = true,
                    Tint = (int)tint,
                    TextType = textType,
                    X = pos.x,
                    Y = pos.y,
                    Z = pos.z,
                    Text = text,
                };
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[DamageColor] coop capture failed: " + e.Message);
            }
        }

        // ★ Postfix：只拿 __state 快照发包。**禁止**在这里读 HasPending / ResolvePending（方法体里本机同步派发已 Consume）。
        private static void Postfix(SendState __state)
        {
            try
            {
                if (!__state.Valid) return;
                if (ZRoutedRpc.instance == null) return;
                // 广播语义与原版 RPC_DamageText 同构（含本机同步派发）； Everybody == 0L，必须写字面符号名不写字面量。
                ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, CoopSyncManager.RpcDamageNumberTint, __state.Tint, __state.TextType, new Vector3(__state.X, __state.Y, __state.Z), __state.Text);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[DamageColor] coop send failed: " + e.Message);
            }
        }
    }

    /// <summary>
    /// 补丁 C（接收端）：原版 <c>DamageText.AddInworldText</c> 上记录「等待染色的新飘字」。
    /// 与既有补丁 B（PatchDdDamageColorApply）完全并列、不改它一行；两 Postfix 谁先跑不保证 ⇒
    /// 本补丁 Prefix 快照当时 HasPending 进 __state.HadContext，Postfix 只看快照。
    /// </summary>
    [HarmonyPatch(typeof(DamageText), "AddInworldText")]
    public static class PatchDdDamageColorCoopTextCapture
    {
        private struct CaptureState
        {
            public bool Visited;    // Prefix 是否取到了 m_worldTexts.Count（反射失败/空则 false）
            public int Count;       // Prefix 时 m_worldTexts.Count
            public bool HadContext; // ★ Prefix 时 PatchDdDamageColorCapture.HasPending 的快照值（不靠 Postfix 读 live 值）
            public int TextType;
            public float X, Y, Z;
            public string Text;
        }

        private static readonly FieldInfo s_worldTextsField = AccessTools.Field(typeof(DamageText), "m_worldTexts");
        private static FieldInfo s_textFieldField;

        private static void Prefix(DamageText __instance, DamageText.TextType type, Vector3 pos, string text, bool mySelf, out CaptureState __state)
        {
            __state = default(CaptureState);
            try
            {
                // ★ 快照：此刻 HasPending 一定还是 true（补丁 A 的 Postfix 要等整条 ApplyDamage 返回才跑）
                __state.HadContext = PatchDdDamageColorCapture.HasPending;
                if (__state.HadContext) return; // 本机有上下文 ⇒ 归补丁 B 管，这里不取 Count 也不记
                __state.TextType = (int)type;
                __state.X = pos.x;
                __state.Y = pos.y;
                __state.Z = pos.z;
                __state.Text = text;
                if (__instance == null || s_worldTextsField == null) return;
                IList list = s_worldTextsField.GetValue(__instance) as IList;
                if (list == null) return;
                __state.Count = list.Count;
                __state.Visited = true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[DamageColor] coop count failed: " + e.Message);
            }
        }

        private static void Postfix(DamageText __instance, CaptureState __state)
        {
            try
            {
                if (__state.HadContext) return; // 只看 Prefix 快照：本机飘字绝不进等待队列
                if (!__state.Visited) return;
                if (DouluoPlugin.CfgDamageNumberColor != null && !DouluoPlugin.CfgDamageNumberColor.Value) return;
                if (ZNet.instance == null || ZNet.instance.GetPeerConnections() <= 0) return; // 单机零开销
                if (__instance == null || s_worldTextsField == null) return;
                IList list = s_worldTextsField.GetValue(__instance) as IList;
                if (list == null || list.Count != __state.Count + 1) return; // 本次没新增（"0" 且 >200 条）⇒ 不记
                object item = list[list.Count - 1];
                if (item == null) return;
                FieldInfo tf = s_textFieldField;
                if (tf == null || tf.DeclaringType != item.GetType())
                {
                    tf = item.GetType().GetField("m_textField", BindingFlags.Public | BindingFlags.Instance);
                    s_textFieldField = tf;
                }
                if (tf == null) return;
                TMP_Text textField = tf.GetValue(item) as TMP_Text;
                if (textField == null) return;
                Color current = textField.color;
                // 口径 B：只染原版白。非白（红/黄/灰/橙/绿）永远不需要染 ⇒ 不记（少建表项）
                if (!DamageNumberColorRules.IsVanillaWhite(current.r, current.g, current.b)) return;
                DamageNumberColorCoopRuntime.OnRemoteTextCreated(
                    DamageNumberTextKey.Create(__state.TextType, __state.X, __state.Y, __state.Z, __state.Text), textField);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[DamageColor] coop text capture failed: " + e.Message);
            }
        }
    }

    /// <summary>
    /// 联机分色的运行期状态：两条配对等待队列 + 染色 + 退世界清空。只在主线程被访问（无锁、零异步）。
    /// 发包不经这里（在补丁 D 的 Postfix 里直接发，见上）。
    /// </summary>
    public static class DamageNumberColorCoopRuntime
    {
        // 色号先到、飘字还没来
        private static readonly DamageNumberPairQueue<int> s_pendingTints =
            new DamageNumberPairQueue<int>(DamageNumberColorCoopRules.MaxPendingEntries, DamageNumberColorCoopRules.PendingTtlSeconds);
        // 飘字先到、色号还没来
        private static readonly DamageNumberPairQueue<TMP_Text> s_waitingTexts =
            new DamageNumberPairQueue<TMP_Text>(DamageNumberColorCoopRules.MaxPendingEntries, DamageNumberColorCoopRules.PendingTtlSeconds);

        // 方向 B：远端飘字被创建（补丁 C Postfix 调；只在本端无本机上下文时）
        internal static void OnRemoteTextCreated(DamageNumberTextKey key, TMP_Text textField)
        {
            try
            {
                float now = Time.time;
                int tint;
                if (s_pendingTints.TryTake(key, now, out tint))
                {
                    Paint(textField, tint);
                    return;
                }
                s_waitingTexts.Add(key, textField, now);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[DamageColor] coop text queue failed: " + e.Message);
            }
        }

        // 方向 A：色号 RPC 到达（CoopSyncManager.RPC_DamageNumberTint 薄壳转发）
        internal static void OnRpcDamageNumberTint(long sender, int tint, int textType, Vector3 pos, string text)
        {
            try
            {
                bool cfgOn = DouluoPlugin.CfgDamageNumberColor == null || DouluoPlugin.CfgDamageNumberColor.Value;
                long selfUid = ZNet.GetUID();
                if (!DamageNumberColorCoopRules.ShouldHandleRemote(sender == selfUid, cfgOn, tint, textType, text)) return;
                DamageNumberTextKey key = DamageNumberTextKey.Create(textType, pos.x, pos.y, pos.z, text);
                float now = Time.time;
                TMP_Text textField;
                if (s_waitingTexts.TryTake(key, now, out textField))
                {
                    Paint(textField, tint);
                    return;
                }
                s_pendingTints.Add(key, tint, now);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_DamageNumberTint failed: " + e.Message);
            }
        }

        // 退世界/换世界：两条队列整清（旧 TMP_Text 引用不留）
        internal static void Reset()
        {
            s_pendingTints.Clear();
            s_waitingTexts.Clear();
        }

        // 与补丁 B 同一套口径：只染原版白、只改 RGB（alpha 原样带回，淡出归原版 UpdateWorldTexts 逐步改 a）。
        private static void Paint(TMP_Text textField, int tint)
        {
            if (textField == null) return;
            if (!DamageNumberColorCoopRules.IsValidTint(tint)) return;
            Color c = textField.color;
            if (!DamageNumberColorRules.IsVanillaWhite(c.r, c.g, c.b)) return;
            int rgb = DamageNumberColorRules.Rgb((DamageNumberTint)tint);
            textField.color = new Color(
                DamageNumberColorRules.Red(rgb),
                DamageNumberColorRules.Green(rgb),
                DamageNumberColorRules.Blue(rgb),
                c.a);
        }
    }
}
