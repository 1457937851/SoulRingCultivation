using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // P2 波 · 片 1b · P2-8「高亮敌对生物」—— 渲染层：**对账式 reconciler**（不在施放入口 spawn）。
    //
    // 权威红线（与 BuffHaloRuntime 同款，每条都有对应 xUnit 负向锁 / 源码锁）：
    //   ① **窗口是唯一权威**：每拍只做「查赋能账本 → 对账标记集合」这一件事，本文件**不建计时器、
    //      不自持 TTL**（源码锁钉「本文件内不出现 `Time.time -`」）。窗口到期 / 用尽 / 被 ClearAll 清场 /
    //      出世界 / 定义重载 ⇒ 账本剔除 ⇒ 下一拍自然全灭（零兜底逻辑）。
    //   ② 零新机制、零数据改载荷：判据 = SkillEmpowerRuntime.SnapshotActive（既是数据源也是权威）；
    //      技能白名单在 Core 的 SkillEagleEyeRules.HighlightEmpowerSkillIds（唯一的扩展位）。
    //   ③ 纯视觉：零碰撞体、零 ZDO/ZNetView、零 RPC、零结算、零新存档键；**纯本地**（队友看不到我的圈，
    //      我也看不到队友的 —— 根因是赋能账本本身「零同步」，见 SkillEmpowerRuntime 头注，属拍板代价）。
    //   ④ 材质/对象纪律：ProcAssets.GetGlowMaterial 每次调用都 new Material ⇒ 每个标记一份、摘除时显式
    //      Destroy；网格共享 ProcAssets.GetOrCreateUnitTorusMesh（禁每标记新建网格）。
    //   ⑤ 开销：窗口全灭时**不调 Character.GetAllCharacters()**（T6 零开销）；开窗后扫全表 + 半径早退。
    //
    // 与 P2-7/P2-1 的边界：本文件不碰 SkillPrimitiveComponents / SoulSkillFx / 伤害管线。
    // ============================================================================================
    internal static class EnemyHighlightRuntime
    {
        /// <summary>标记环的世界半径（米，单位圆环 localScale）。</summary>
        private const float MarkerRadiusMeters = 0.55f;

        /// <summary>标记环离地高度（米）：贴脚底、不埋进地形。</summary>
        private const float MarkerHeightMeters = 0.06f;

        /// <summary>标记底色（琥珀金：与四元素色都不撞，避免被读成「这个怪带火属性」）。</summary>
        private static readonly Color MarkerColor = new Color(1f, 0.82f, 0.28f, 1f);

        /// <summary>一个敌人身上的标记（对象 / 渲染器 / 独占材质实例）。</summary>
        private sealed class Marker
        {
            public GameObject Go;
            public MeshRenderer Renderer;
            public Material Mat;
        }

        private static readonly Dictionary<int, Marker> s_markers = new Dictionary<int, Marker>();

        // 复用缓冲（禁每拍分配）：窗口快照 + 新标记候选
        private static readonly List<SkillEmpowerState> s_windowBuffer = new List<SkillEmpowerState>(SkillEmpowerRuntime.MaxStatesPerOwner);
        private static readonly List<Candidate> s_candidates = new List<Candidate>(64);
        private static readonly List<int> s_stale = new List<int>(16);

        private static bool s_warned;

        private struct Candidate
        {
            public int Id;
            public Character Body;
            public float DistanceSqr;
        }

        /// <summary>
        /// 每 0.15s 节拍（与 BuffHaloRuntime.Tick 同块同拍）对账一次。异常不外溢：
        /// 纯视觉坏了不许带塌 HUD 那一整块（对齐 BuffHalo / ShieldBarOverlay 的「失败仅告警不阻断」口径）。
        /// </summary>
        public static void Tick(Player player)
        {
            try
            {
                TickCore(player);
            }
            catch (Exception e)
            {
                if (!s_warned)
                {
                    s_warned = true;
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[EagleEye] tick failed: " + e.Message);
                }
            }
        }

        private static void TickCore(Player player)
        {
            // 玩家没了 / 死了 ⇒ 全清（规格 T4 的「玩家死亡」一项；视觉层判死，账本只读不写）
            if (player == null || player.IsDead())
            {
                ClearAll();
                return;
            }

            float now = Time.time;
            int active = SkillEmpowerRuntime.SnapshotActive(player.GetInstanceID(), now, s_windowBuffer);
            bool lit = active > 0 && SkillEagleEyeRules.AnyHighlightWindow(s_windowBuffer, now);
            if (!lit)
            {
                // T6：窗口全灭 ⇒ 全清并**早退**（不扫全表、不建任何对象）
                ClearAll();
                return;
            }

            List<Character> all = Character.GetAllCharacters();
            if (all == null)
            {
                ClearAll();
                return;
            }

            Vector3 origin = player.transform.position;
            float markSqr = SkillEagleEyeRules.RadiusMeters * SkillEagleEyeRules.RadiusMeters;

            // ---- 第一步：摘除（窗口亮着，但目标死了 / 走远 / Unity 对象已销毁）----
            s_stale.Clear();
            foreach (KeyValuePair<int, Marker> pair in s_markers)
            {
                Character body = FindBody(all, pair.Key);
                float meters = body != null ? HorizontalDistance(origin, body.transform.position) : float.MaxValue;
                bool dead = body == null || body.IsDead();
                if (!SkillEagleEyeRules.ShouldDrop(dead, meters, true))
                {
                    pair.Value.Go.transform.position = body.transform.position + Vector3.up * MarkerHeightMeters;
                    continue;
                }
                s_stale.Add(pair.Key);
            }
            for (int i = 0; i < s_stale.Count; i++) RemoveMarker(s_stale[i]);
            s_stale.Clear();

            // ---- 第二步：补建（新敌人进圈 ⇒ 0.15s 内补上；本次未超帽才补）----
            int capacity = SkillEagleEyeRules.MaxMarkers - s_markers.Count;
            if (capacity <= 0) return;

            s_candidates.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                Character c = all[i];
                if (c == null || c is Player) continue;
                int id = c.GetInstanceID();
                if (s_markers.ContainsKey(id)) continue;
                if (c.IsDead()) continue;
                if (!SkillTargetSnapshot.IsHostileEnemy(player, c)) continue;
                float distanceSqr = HorizontalDistanceSqr(origin, c.transform.position);
                if (distanceSqr > markSqr) continue;
                s_candidates.Add(new Candidate { Id = id, Body = c, DistanceSqr = distanceSqr });
            }
            if (s_candidates.Count == 0) return;

            // 超帽时按距离升序保留近的（Boss 召唤潮护栏；确定性排序 = 相同距离按 instance id）
            if (s_candidates.Count > capacity)
            {
                s_candidates.Sort(CompareByDistance);
            }
            int build = s_candidates.Count < capacity ? s_candidates.Count : capacity;
            for (int i = 0; i < build; i++)
            {
                CreateMarker(s_candidates[i].Id, s_candidates[i].Body);
            }
            s_candidates.Clear();
        }

        private static int CompareByDistance(Candidate a, Candidate b)
        {
            int byDistance = a.DistanceSqr.CompareTo(b.DistanceSqr);
            if (byDistance != 0) return byDistance;
            return a.Id.CompareTo(b.Id);
        }

        /// <summary>
        /// 从全表里按 instance id 找活体（标记的键是 instance id，不是引用：怪物被销毁后旧引用会变成
        /// Unity 假 null，用 id 找回才是稳定口径）。找不到（已销毁/离场）返回 null ⇒ 调用方按「该摘」处理。
        /// </summary>
        private static Character FindBody(List<Character> all, int id)
        {
            for (int i = 0; i < all.Count; i++)
            {
                Character c = all[i];
                if (c == null) continue;
                if (c.GetInstanceID() == id) return c;
            }
            return null;
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float d = HorizontalDistanceSqr(a, b);
            return d <= 0f ? 0f : Mathf.Sqrt(d);
        }

        private static float HorizontalDistanceSqr(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return dx * dx + dz * dz;
        }

        /// <summary>新建一个地面光环标记（独占材质实例；网格共享）。</summary>
        private static void CreateMarker(int id, Character body)
        {
            var go = new GameObject("dd_eagle_eye_marker");
            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = ProcAssets.GetOrCreateUnitTorusMesh();   // 单位圆环（网格半径 1）⇒ localScale 即世界半径
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            Material mat = ProcAssets.GetGlowMaterial(MarkerColor);
            if (mat != null)
            {
                ProcAssets.SetMaterialColor(mat, MarkerColor);
                renderer.sharedMaterial = mat;
            }
            float r = MarkerRadiusMeters;
            go.transform.localScale = new Vector3(r, r, r);
            go.transform.position = body.transform.position + Vector3.up * MarkerHeightMeters;

            s_markers[id] = new Marker { Go = go, Renderer = renderer, Mat = mat };
        }

        /// <summary>摘除一个标记：销毁对象与**独占材质**（GetGlowMaterial 每次 new Material，不销毁就是泄漏）。</summary>
        private static void RemoveMarker(int id)
        {
            Marker marker;
            if (!s_markers.TryGetValue(id, out marker)) return;
            s_markers.Remove(id);
            DestroyMarker(marker);
        }

        private static void DestroyMarker(Marker marker)
        {
            if (marker == null) return;
            if (marker.Mat != null) UnityEngine.Object.Destroy(marker.Mat);
            marker.Mat = null;
            if (marker.Go != null) UnityEngine.Object.Destroy(marker.Go);
            marker.Go = null;
            marker.Renderer = null;
        }

        /// <summary>全清（窗口灭 / 玩家死亡 / 目标全离场）：销毁全部标记与材质。</summary>
        private static void ClearAll()
        {
            if (s_markers.Count == 0) return;
            foreach (KeyValuePair<int, Marker> pair in s_markers) DestroyMarker(pair.Value);
            s_markers.Clear();
        }

        /// <summary>退世界清理（DouluoDalu.Update 的 !inWorld 分支调用，与 BuffHaloRuntime.ResetOnExitWorld 同处）：全清 + 复位告警闩。</summary>
        public static void ResetOnExitWorld()
        {
            ClearAll();
            s_windowBuffer.Clear();
            s_candidates.Clear();
            s_stale.Clear();
            s_warned = false;
        }

        /// <summary>当前标记数（端内探针 / xUnit 源码锁的只读审计口）。</summary>
        public static int MarkerCount { get { return s_markers.Count; } }
    }
}
