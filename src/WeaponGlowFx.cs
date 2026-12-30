using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // 器武魂真身武器光膜（波 truebody-glow，A 材质自发光路线；C 半透明壳留后续精修候选）
    //
    // 拍板口径（尘 2026-12-01）：
    //  - 器档（器武魂 + 辅助四档，拍拍板 A 共 9 档）真身期间人与手持物都不放大
    //    （体型倍率走 BeastScaleRules.TrueBodyVisualScaleFor = 1.0），视觉改为武器/实体防具覆武魂色光膜；
    //    **仅兽/Boss 保留 ×1.3 放大（视觉零改动）**。
    //  - 仅本地可见：本文件**零 ZDO / 零 RPC / 零 CoopSync 新增**，联机队友看到光膜归后续波。
    //    2026-12-30 A2 拍板：队友可见已实装——零新 RPC / 零新 ZDO 键，复用既有 4Hz 玩家视觉镜像
    //    （dd_vis_morph / SoulId），远端玩家走本文件独立的多份登记表 s_remote（本地单例语义 s_entries 零改动）。
    //  - 无 cfg 键：强度唯一真源 BeastScaleRules.WeaponGlowEmissionIntensity（Core 常量单源）。
    //
    // 材质纪律（硬约束）：
    //  - 只克隆 renderer 现成的 sharedMaterial（new Material(src)），**严禁 Shader.Find("Standard")**：
    //    Valheim 会剥离 Standard shader 导致洋红（ProcAssets.cs / SpiritPhantom.cs 探针实证）。
    //  - HasProperty 守卫逐属性写，绝不盲写；shader 不认任何可用属性时一次性日志 + 跳过该槽。
    //  - 自克隆材质逐个登记，还原时先写回原 sharedMaterials 再 Destroy 克隆，绝不泄漏、绝不留下销毁态材质引用。
    //
    // 生命周期（全退出挂点，逐一接线见 SkillSystem / BeastForm）：
    //  - 进入：SkillSystem.TrueBody 器档分支 Apply；
    //  - 刷新：SkillSystem.TickTrueBody 每帧 Tick（只在引用失配时重建：换武器 / 双手切换 / 收起后重拔）；
    //  - 退出：SkillSystem.EndTrueBody（到期 / 死亡 / 洗练 / dd_setsoul 共用）×
    //          SkillSystem.ResetOnExitWorld / BeastForm.ResetOnExitWorld（退世界兜底）。
    //
    // 每帧成本：Tick 只做「引用相等」比较（已登记 Renderer 是否失效 + 挂点直接子物体采样），
    // 绝不每帧 GetComponentsInChildren 全扫描；只有采样失配才重建。
    public static class WeaponGlowFx
    {
        // 单个 Renderer 的光膜登记：原材质组 + 实际写入的材质组（未支持自发光/染色的槽保持原引用）
        private sealed class Entry
        {
            public Renderer Renderer;
            public Material[] Originals;
            public Material[] Applied;
        }

        private static readonly List<Entry> s_entries = new List<Entry>();
        // 重建时的渲染器扫描缓冲（复用，避免每次换武器都新分配）
        private static readonly List<Renderer> s_scan = new List<Renderer>();
        // 挂点直接子物体采样：上次 / 本次（容量固定小数组语义，逐项比较零分配）
        private static readonly List<int> s_sampleLast = new List<int>();
        private static readonly List<int> s_sampleCur = new List<int>();
        private static readonly HashSet<string> s_warnedNoWeapon = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> s_warnedNoArmorMesh = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> s_warnedShaders = new HashSet<string>(StringComparer.Ordinal);
        private static int s_ownerId;

        // ---------- 2026-12-30 A2（队友可见）：远端玩家独立登记表 ----------
        // 本地玩家仍用单例 s_entries / s_ownerId（行为零改动）；远端按 Player.GetInstanceID() 多份登记。
        // 零新 RPC / 零新 ZDO 键：判据由 Core WeaponGlowRemoteRules 读既有视觉镜像，宿主在 CoopSyncManager 4Hz 循环调用 SyncRemote。
        private sealed class RemoteSlot
        {
            public Player Owner;
            public string SoulId = "";
            public readonly List<Entry> Entries = new List<Entry>();
            public readonly List<int> SampleLast = new List<int>();
        }

        private static readonly Dictionary<int, RemoteSlot> s_remote = new Dictionary<int, RemoteSlot>();
        private static readonly List<Renderer> s_remoteScan = new List<Renderer>();
        private static readonly List<int> s_remoteSampleCur = new List<int>();

        /// <summary>当前是否已贴光膜（TickTrueBody 无真身态时据此判断是否需兜底清场）。</summary>
        public static bool Active { get { return s_entries.Count > 0; } }

        /// <summary>
        /// 贴光膜（进入真身 / 引用失配重建共用）。幂等：先还原上一轮，再按当前手持武器 + 实体防具重新收集。
        /// 拿不到任何可贴渲染器时只打一次性日志并无操作——绝不抛异常阻断真身施放。
        /// 注意：重建只走 RestoreEntries（不清日志去重集合），否则每次换武器都会把一次性日志变成重复日志。
        /// 拍板 B：收集范围 = 手持武器挂点 + Visual 子树下可识别的实体防具配件（护甲档无武器时光膜主体在防具）。
        /// </summary>
        public static void Apply(Player player, string soulId)
        {
            if (player == null) return;
            RestoreEntries();  // 首步：先还原上一轮（防双贴膜叠层/克隆材质泄漏），它必须先于收集与贴膜
            s_ownerId = player.GetInstanceID();

            CollectWeaponRenderers(player, s_scan);
            int weaponCount = s_scan.Count;
            CollectArmorRenderers(player, s_scan, soulId);
            if (s_scan.Count == 0)
            {
                string key = s_ownerId.ToString() + ":" + (soulId ?? "");
                if (s_warnedNoWeapon.Add(key))
                {
                    DouluoPlugin.Log.LogWarning("[WeaponGlow] 未找到魂绑手持件或可识别防具渲染器，本真身不贴光膜 soulId="
                        + (soulId ?? "") + "（不影响真身机制与体型）");
                }
                BuildSample(player, s_sampleLast);
                return;
            }
            if (weaponCount == 0 && s_warnedNoWeapon.Add(s_ownerId.ToString() + ":armor-only:" + (soulId ?? "")))
            {
                // 护甲档常态：无手持武器、只贴防具；写一条 Info 便于端内对账（非异常）
                DouluoPlugin.Log.LogInfo("[WeaponGlow] 仅防具贴膜（无魂绑手持件）soulId=" + (soulId ?? ""));
            }

            Color glow = GlowColorFor(soulId);
            for (int i = 0; i < s_scan.Count; i++)
            {
                Entry entry = BuildEntry(s_scan[i], glow);
                if (entry != null) s_entries.Add(entry);
            }
            BuildSample(player, s_sampleLast);
        }

        /// <summary>
        /// 每帧刷新守卫（TickTrueBody 调用）：只在「已登记渲染器失效 / 材质被外部换回 / 挂点武器集合变化」
        /// 三种情形下重建；其余一律零操作。
        /// </summary>
        public static void Tick(Player player, string soulId)
        {
            if (player == null) return;
            // 换玩家（首次进入 / 重生）：本轮直接重建
            if (s_ownerId != player.GetInstanceID())
            {
                Apply(player, soulId);
                return;
            }
            // 先做廉价采样比较（挂点直接子物体引用/激活态）：失配才重扫（换武器 / 双手切换 / 拔出）
            if (!WeaponSetUnchanged(player))
            {
                Apply(player, soulId);
                return;
            }
            // 采样未变且本就无光膜（如真身期间徒手）：一律零操作，禁每帧重扫/重建
            if (s_entries.Count == 0) return;
            if (!StillApplied()) Apply(player, soulId);
        }

        /// <summary>
        /// 还原全部光膜（退出挂点共用）。无参：登记表是本地单玩家语义（只有 m_localPlayer 会开真身），
        /// 退世界/死亡等拿不到玩家的路径也能兜底清；带参数的 Clear(Player) 重载已删除（参数被忽略会误导调用方）。
        /// </summary>
        public static void Clear()
        {
            RestoreEntries();
            // 一次性日志去重集合随之清空（对标 BeastMorph.s_warnedMountKeys / FormPartMaterial.s_failedKeys 先例）：
            // 退世界/重登后场景重建、材质与安装关系可能完全不同，旧去重键会让真问题被静默吞掉。
            s_warnedNoWeapon.Clear();
            s_warnedNoArmorMesh.Clear();
            s_warnedShaders.Clear();
        }

        // 只还原登记与采样，不碰日志去重集合（Apply 重建时用：重建不应让一次性日志变成重复日志）
        private static void RestoreEntries()
        {
            for (int i = 0; i < s_entries.Count; i++) Restore(s_entries[i]);
            s_entries.Clear();
            s_sampleLast.Clear();
            s_ownerId = 0;
        }

        // ================================================================================================
        // 2026-12-30 A2（队友可见）：远端玩家光膜（独立登记表，不碰本地 s_entries / s_sampleLast）
        //   条件：Core WeaponGlowRemoteRules.ShouldGlow(soulId, morphMode, isDead)
        //     = 活着 ∧ MorphMode >= 2（武魂真身）∧ SoulId 属器/辅助档（BeastScaleRules.IsVesselArchetype）
        //   调用：CoopSyncManager.TickVisualMirror 4Hz 逐远端玩家调用；离场/退世界由宿主清场。
        // ================================================================================================

        /// <summary>
        /// 远端玩家光膜同步（4Hz 视觉镜像拍子调用，幂等）：应发光 ⇒ 维护该玩家的光膜集；否则清场。
        /// 引用失效重建口径同本地 Tick（换玩家对象 / 换武魂 / 挂点或防具采样变化 / 渲染器失配 ⇒ 重建）。
        /// 绝不抛异常；零新 RPC / 零新 ZDO 键。
        /// </summary>
        public static void SyncRemote(Player remote, PlayerVisualState state)
        {
            if (remote == null) return;
            int pid = remote.GetInstanceID();
            string soulId = state != null ? (state.SoulId ?? "") : "";
            int morphMode = state != null ? state.MorphMode : 0;
            if (!WeaponGlowRemoteRules.ShouldGlow(soulId, morphMode, remote.IsDead()))
            {
                ClearRemote(pid);
                return;
            }
            RemoteSlot slot;
            if (!s_remote.TryGetValue(pid, out slot))
            {
                slot = new RemoteSlot();
                s_remote[pid] = slot;
                ApplyRemote(slot, remote, soulId);
                return;
            }
            if (!ReferenceEquals(slot.Owner, remote) || !string.Equals(slot.SoulId, soulId, StringComparison.Ordinal))
            {
                ApplyRemote(slot, remote, soulId);
                return;
            }
            if (!RemoteSetUnchanged(remote, slot))
            {
                ApplyRemote(slot, remote, soulId);
                return;
            }
            if (slot.Entries.Count == 0) return;
            if (!RemoteStillApplied(slot)) ApplyRemote(slot, remote, soulId);
        }

        /// <summary>远端某玩家不再应发光 / 离场：还原并销毁该玩家的克隆材质（无该玩家登记时 O(1) 早退）。</summary>
        public static void ClearRemote(int pid)
        {
            RemoteSlot slot;
            if (!s_remote.TryGetValue(pid, out slot)) return;
            RestoreSlot(slot);
            s_remote.Remove(pid);
        }

        /// <summary>退世界清场（CoopSyncManager.ResetOnExitWorld）：还原全部远端光膜，不动本地单例。</summary>
        public static void ClearRemoteAll()
        {
            if (s_remote.Count == 0) return;
            var slots = new List<RemoteSlot>(s_remote.Values);
            s_remote.Clear();
            for (int i = 0; i < slots.Count; i++) RestoreSlot(slots[i]);
        }

        /// <summary>兜底清扫：不在当前在场集合里的远端登记全部还原（防远端玩家对象被直接销毁后残留克隆材质）。</summary>
        public static void ClearRemoteAbsent(HashSet<int> activeIds, int localId)
        {
            if (s_remote.Count == 0) return;
            List<int> stale = null;
            foreach (var kv in s_remote)
            {
                if (kv.Key == localId) continue;
                if (activeIds != null && activeIds.Contains(kv.Key)) continue;
                if (stale == null) stale = new List<int>();
                stale.Add(kv.Key);
            }
            if (stale == null) return;
            for (int i = 0; i < stale.Count; i++) ClearRemote(stale[i]);
        }

        /// <summary>当前远端光膜登记数（诊断/探针用；本地逻辑仍读 <see cref="Active"/>）。</summary>
        public static int RemoteSlotCount { get { return s_remote.Count; } }

        private static void ApplyRemote(RemoteSlot slot, Player remote, string soulId)
        {
            if (slot == null || remote == null) return;
            RestoreSlot(slot);
            slot.Owner = remote;
            slot.SoulId = soulId ?? "";
            s_remoteScan.Clear();
            // 远端玩家读不到对方背包 customData（dd_soulbound 未同步）⇒ 不做魂绑过滤，直接收双手挂点：
            // 器/辅助档真身期按装备纪律手持的就是魂绑武器/工具；防具收集与本地同一白名单（独立静默版，不串本地日志键）。
            VisEquipment vis = BeastMorph.GetVisEquipment(remote);
            if (vis != null)
            {
                CollectMount(vis.m_rightHand, s_remoteScan);
                CollectMount(vis.m_leftHand, s_remoteScan);
            }
            CollectRemoteArmorRenderers(remote, s_remoteScan);
            if (s_remoteScan.Count > 0)
            {
                Color glow = GlowColorFor(slot.SoulId);
                for (int i = 0; i < s_remoteScan.Count; i++)
                {
                    Entry entry = BuildEntry(s_remoteScan[i], glow);
                    if (entry != null) slot.Entries.Add(entry);
                }
            }
            BuildRemoteSample(remote, slot.SampleLast, slot.Entries);
        }

        private static void RestoreSlot(RemoteSlot slot)
        {
            if (slot == null) return;
            for (int i = 0; i < slot.Entries.Count; i++) Restore(slot.Entries[i]);
            slot.Entries.Clear();
            slot.SampleLast.Clear();
            slot.Owner = null;
        }

        private static bool RemoteStillApplied(RemoteSlot slot)
        {
            if (slot == null) return false;
            for (int i = 0; i < slot.Entries.Count; i++)
            {
                Entry entry = slot.Entries[i];
                if (entry == null || entry.Renderer == null) return false;
                Material expectFirst = entry.Applied != null && entry.Applied.Length > 0 ? entry.Applied[0] : null;
                if (!ReferenceEquals(entry.Renderer.sharedMaterial, expectFirst)) return false;
            }
            return true;
        }

        private static bool RemoteSetUnchanged(Player remote, RemoteSlot slot)
        {
            BuildRemoteSample(remote, s_remoteSampleCur, slot.Entries);
            if (s_remoteSampleCur.Count != slot.SampleLast.Count) return false;
            for (int i = 0; i < s_remoteSampleCur.Count; i++)
            {
                if (s_remoteSampleCur[i] != slot.SampleLast[i]) return false;
            }
            return true;
        }

        private static void BuildRemoteSample(Player remote, List<int> into, List<Entry> entries)
        {
            into.Clear();
            VisEquipment vis = BeastMorph.GetVisEquipment(remote);
            if (vis != null)
            {
                AddMountSample(vis.m_rightHand, into);
                AddMountSample(vis.m_leftHand, into);
            }
            else
            {
                into.Add(0);
            }
            AddMountSample(FindVisualRoot(remote), into);
            AddEntriesSampleFor(entries, into);
        }

        private static void AddEntriesSampleFor(List<Entry> entries, List<int> into)
        {
            into.Add(entries != null ? entries.Count : 0);
            if (entries == null) return;
            for (int i = 0; i < entries.Count; i++)
            {
                Entry e = entries[i];
                if (e == null || e.Renderer == null)
                {
                    into.Add(-2);
                    continue;
                }
                into.Add(e.Renderer.GetInstanceID());
                into.Add(e.Renderer.gameObject != null && e.Renderer.gameObject.activeInHierarchy ? 1 : 0);
            }
        }

        // 远端防具收集（静默版）：与本地 CollectArmorRenderers 同一白名单/黑名单（共用 IsArmorCandidate /
        // IsModOwned / FindVisualRoot），仅少了「用本地 s_ownerId 记账的一次性诊断日志」——不串本地日志去重键。
        // （本地集实现体被 TrueBodyGlowTests 源码锁按原名/原签名锁住，故不合并为单一工厂。）
        private static void CollectRemoteArmorRenderers(Player player, List<Renderer> into)
        {
            Transform visual = FindVisualRoot(player);
            if (visual == null) return;
            Renderer[] rs = visual.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i];
                if (r == null) continue;
                if (r.GetComponentInParent<DdMorphPart>() != null) continue;
                if (IsModOwned(r.gameObject)) continue;
                if (!IsArmorCandidate(r)) continue;
                if (r.sharedMaterial == null) continue;
                if (into.Contains(r)) continue;
                into.Add(r);
            }
        }

        // ---------- 应用侧 ----------

        private static Color GlowColorFor(string soulId)
        {
            // 武魂色唯一真源：wuhun.csv tint_rgb（BeastFormRules.TintFor），禁新造色值；
            // 强度唯一真源：BeastScaleRules.WeaponGlowEmissionIntensity（Core 常量单源）
            BeastTint tint = BeastFormRules.TintFor(soulId);
            float k = BeastScaleRules.WeaponGlowEmissionIntensity;
            return new Color(tint.R * k, tint.G * k, tint.B * k, tint.A);
        }

        private static Entry BuildEntry(Renderer r, Color glow)
        {
            if (r == null || r.sharedMaterial == null) return null;
            Material[] originals = r.sharedMaterials;
            if (originals == null || originals.Length == 0) return null;

            Material[] applied = new Material[originals.Length];
            bool any = false;
            for (int i = 0; i < originals.Length; i++)
            {
                Material src = originals[i];
                applied[i] = src;
                if (src == null) continue;
                Material clone = GlowClone(src, glow);
                if (clone == null) continue;
                applied[i] = clone;
                any = true;
            }
            if (!any) return null;

            r.sharedMaterials = applied;
            return new Entry { Renderer = r, Originals = originals, Applied = applied };
        }

        // 克隆原材质 → 开自发光并染武魂色；无自发光通道时降级写 _Color/_SkinColor；
        // 两者皆无则销毁克隆 + 一次性日志后跳过该槽（返回 null）。
        private static Material GlowClone(Material src, Color glow)
        {
            if (src == null) return null;
            Material m = new Material(src); // 只克隆现成材质：绝不 Shader.Find（Valheim 剥离致洋红）
            if (m.HasProperty("_EmissionColor"))
            {
                m.SetColor("_EmissionColor", glow);
                m.EnableKeyword("_EMISSION");
                return m;
            }
            bool hasColor = m.HasProperty("_Color");
            bool hasSkin = m.HasProperty("_SkinColor");
            if (hasColor) m.SetColor("_Color", glow);
            if (hasSkin) m.SetColor("_SkinColor", glow);
            if (hasColor || hasSkin) return m;

            UnityEngine.Object.Destroy(m);
            LogUnsupportedShaderOnce(src);
            return null;
        }

        // ---------- 还原侧 ----------

        private static void Restore(Entry entry)
        {
            if (entry == null) return;
            // 先把原材质写回渲染器，再销毁克隆：顺序反了会留下「引用已销毁材质」的洋红/粉块
            if (entry.Renderer != null && entry.Originals != null && entry.Originals.Length > 0)
            {
                entry.Renderer.sharedMaterials = entry.Originals;
            }
            if (entry.Applied == null) return;
            for (int i = 0; i < entry.Applied.Length; i++)
            {
                Material m = entry.Applied[i];
                if (m == null) continue;
                if (entry.Originals != null && i < entry.Originals.Length && ReferenceEquals(m, entry.Originals[i])) continue;
                UnityEngine.Object.Destroy(m);
            }
        }

        // ---------- 刷新守卫辅助 ----------

        // 已登记渲染器是否仍然承载我们的克隆材质：对象被销毁（换武器）或材质被外部整组换回 → false ⇒ 重建
        private static bool StillApplied()
        {
            for (int i = 0; i < s_entries.Count; i++)
            {
                Entry entry = s_entries[i];
                if (entry == null || entry.Renderer == null) return false;
                Material expectFirst = entry.Applied != null && entry.Applied.Length > 0 ? entry.Applied[0] : null;
                if (!ReferenceEquals(entry.Renderer.sharedMaterial, expectFirst)) return false;
            }
            return true;
        }

        // 挂点直接子物体采样比较（换武器 / 双手切换 / 收起武器 SetActive 变化都在这一层可见）
        private static bool WeaponSetUnchanged(Player player)
        {
            BuildSample(player, s_sampleCur);
            if (s_sampleCur.Count != s_sampleLast.Count) return false;
            for (int i = 0; i < s_sampleCur.Count; i++)
            {
                if (s_sampleCur[i] != s_sampleLast[i]) return false;
            }
            return true;
        }

        private static void BuildSample(Player player, List<int> into)
        {
            into.Clear();
            VisEquipment vis = BeastMorph.GetVisEquipment(player);
            if (vis == null)
            {
                into.Add(0);
                return;
            }
            AddMountSample(vis.m_rightHand, into);
            AddMountSample(vis.m_leftHand, into);
            // 拍板 B：防具变化也要进采样——Visual 根的直接子物体（层级/引用/激活态）+ 已登记渲染器的
            // 激活位。穿甲/脱甲若走 SetActive 则采样失配→重建一次（重建后重新记录新状态，不会循环重建）。
            AddMountSample(FindVisualRoot(player), into);
            AddEntriesSample(into);
        }

        // 已登记渲染器采样：instanceID + 激活位（盖「脱甲 SetActive(false)」「换武器后旧渲染器仍存活」）
        private static void AddEntriesSample(List<int> into)
        {
            into.Add(s_entries.Count);
            for (int i = 0; i < s_entries.Count; i++)
            {
                Entry e = s_entries[i];
                if (e == null || e.Renderer == null)
                {
                    into.Add(-2);
                    continue;
                }
                into.Add(e.Renderer.GetInstanceID());
                into.Add(e.Renderer.gameObject != null && e.Renderer.gameObject.activeInHierarchy ? 1 : 0);
            }
        }

        private static void AddMountSample(Transform mount, List<int> into)
        {
            if (mount == null)
            {
                into.Add(-1);
                return;
            }
            into.Add(mount.GetInstanceID());
            int n = mount.childCount;
            into.Add(n);
            for (int i = 0; i < n; i++)
            {
                Transform child = mount.GetChild(i);
                if (child == null)
                {
                    into.Add(0);
                    continue;
                }
                into.Add(child.GetInstanceID());
                into.Add(child.gameObject != null && child.gameObject.activeSelf ? 1 : 0);
            }
        }

        // ---------- 渲染器收集 ----------

        // 防御式收集手持武器视觉 Renderer：
        //  - 挂点取 VisEquipment.m_rightHand / m_leftHand（原版武器实例挂点；父节点关系未端内反编译证实，
        //    取不到就只是空集 → Apply 走一次性日志 + 无操作）；
        //  - 排除玩家本体/手部蒙皮网格（SkinnedMeshRenderer）、附体挂件（DdMorphPart 祖先）、
        //    本 mod 自建物件（dd_ 前缀，含真身克隆 dd_trueform_）。
        private static void CollectWeaponRenderers(Player player, List<Renderer> into)
        {
            into.Clear();
            VisEquipment vis = BeastMorph.GetVisEquipment(player);
            if (vis == null) return;
            // G 片（cast-gate 规格 §5-4）：**只给魂绑手持件贴光膜**，原生武器一律不发光。
            // 为什么必须加这条：留包即可之后「手里拿普通铁剑、武魂武器在包里」是常态；旧实现把两只手的挂点
            // 无条件全收（无任何魂绑过滤），真身期会把玩家的原生铁剑染成武魂色 —— 玩家读到的信号是
            // 「这把铁剑是武魂武器」，与施法门/HUD 的口径正相反。
            // 判据与门/HUD 同源：`SkillSystem.IsSoulboundItem`（dd_soulbound）+ `EquipDisciplineRules.IsHeldWeaponType`
            // （含 Tool=19；盾/护甲不在表内）。逐手判定 ⇒ 左手盾/火把不会因右手是魂绑件被顺带染色。
            if (IsSoulboundHandMounted(player, true)) CollectMount(vis.m_rightHand, into);
            if (IsSoulboundHandMounted(player, false)) CollectMount(vis.m_leftHand, into);
        }

        /// <summary>
        /// 该手（手槽）此刻挂着的是不是我们的魂绑手持件。
        /// 刻意读 <see cref="PatchSoulAttackGate.GetRightItem"/> / <see cref="PatchSoulAttackGate.GetLeftItem"/>
        /// （与施法门那一对助手同一反射口径），**不用** `GetCurrentWeapon`：空手时它会回落 m_unarmedWeapon，
        /// 爪/防具态会把裸拳读成「武器」。隐藏槽不算：隐藏期间挂点本身是空的，没有渲染器可收。
        /// </summary>
        private static bool IsSoulboundHandMounted(Player player, bool rightHand)
        {
            ItemDrop.ItemData item = rightHand
                ? PatchSoulAttackGate.GetRightItem(player)
                : PatchSoulAttackGate.GetLeftItem(player);
            return item != null
                && item.m_shared != null
                && SkillSystem.IsSoulboundItem(item)
                && EquipDisciplineRules.IsHeldWeaponType((int)item.m_shared.m_itemType);
        }

        private static void CollectMount(Transform mount, List<Renderer> into)
        {
            if (mount == null) return;
            Renderer[] rs = mount.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i];
                if (r == null) continue;
                if (r is SkinnedMeshRenderer) continue;
                if (r.GetComponentInParent<DdMorphPart>() != null) continue;
                if (IsModOwned(r.gameObject)) continue;
                if (r.sharedMaterial == null) continue;
                if (into.Contains(r)) continue;
                into.Add(r);
            }
        }

        private static bool IsModOwned(GameObject go)
        {
            if (go == null) return true;
            Transform t = go.transform;
            while (t != null)
            {
                if (t.name != null && t.name.StartsWith("dd_", StringComparison.Ordinal)) return true;
                t = t.parent;
            }
            return false;
        }

        // ---------- 防具渲染器收集（拍板 B：护甲档真身的光膜主体） ----------

        // 玩家本体/裸露部位名字关键词（必须先于防具白名单判定，否则 body 含 armor 色材质也误贴）。
        // **A6 已知误剔风险**：“ear” 是子串匹配，会连带命中 spear / bear / gear 等名字（若某武器/挂件
        // 名叫 “bear…” 会被误剔）——本波不动匹配逻辑（端内无证据需要词边界）；若端内探针发现某正常
        // 防具/配件被误剔，改为词边界匹配（如按 “_ear” / “ear_” / “ ears” 边界或直接删 “ear”）。
        private static readonly string[] s_bodyNameHints = { "body", "skin", "hair", "beard", "face", "eye", "mouth", "nose", "ear" };

        // 实体防具配件名字关键词（头盔/胸甲/腿甲/披风/肩甲/腰带/兜帽）
        private static readonly string[] s_armorNameHints = { "cape", "cloak", "shoulder", "armor", "chest", "legs", "leg_armor", "helmet", "hood", "belt" };

        /// <summary>
        /// 收集玩家身上的实体防具配件 Renderer（与武器 Entry 同表管理）。
        ///
        /// 识别口径（保守，端内可调；不确定的宁可跳过也绝不误贴玩家本体）：
        ///  1. 只在玩家 `Visual` 子树内找（`player.transform.Find("Visual")`，找不到就提前返回 + 一次性 Info）；
        ///  2. 先过身体黑名单（body/skin/hair/beard/face/eye/mouth/nose/ear）——玩家本体蒙皮网格绝不入表，
        ///     否则整个人发光会与远端 tint 通道叠加过曝；
        ///  3. 再过防具白名单（cape/cloak/shoulder/armor/chest/legs/helmet/hood/belt）；
        ///  4. 剔附体挂件（DdMorphPart）、本 mod 自建物件（dd_ 前缀）。
        ///
        /// **已知不确定性**：原版多数防具是「换玩家 body 材质」而非独立 mesh，此时 Visual 子树里根本没有
        /// 防具 Renderer ⇒ 收集为空；只有披风/肩甲/个别配件有独立网格。识别不到时打一次性 Info 说明
        /// （不告警、不阻断），护甲档是否真能看到光膜需端内探针确认（记债 ⑰）。
        /// </summary>
        private static void CollectArmorRenderers(Player player, List<Renderer> into, string soulId)
        {
            Transform visual = FindVisualRoot(player);
            if (visual == null)
            {
                // A-3：Visual 根找不到也要留痕——否则记债⑯的端内探针步骤①（看日志判断是哪类失败）会误判
                // 成「Visual 子树扫过但无防具 mesh」。一次性 Info，不阻断真身。
                if (s_warnedNoArmorMesh.Add(s_ownerId.ToString() + ":novisual:" + (soulId ?? "")))
                {
                    DouluoPlugin.Log.LogInfo("[WeaponGlow] 未找到玩家 Visual 根（player.transform.Find(\"Visual\") = null），"
                        + "防具光膜跳过 soulId=" + (soulId ?? ""));
                }
                return;
            }
            Renderer[] rs = visual.GetComponentsInChildren<Renderer>(true);
            int scanned = 0;
            int armorFound = 0;
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i];
                if (r == null) continue;
                scanned++;
                if (r.GetComponentInParent<DdMorphPart>() != null) continue;
                if (IsModOwned(r.gameObject)) continue;
                if (!IsArmorCandidate(r)) continue;
                if (r.sharedMaterial == null) continue;
                if (into.Contains(r)) continue;
                into.Add(r);
                armorFound++;
            }
            if (scanned > 0 && armorFound == 0 && s_warnedNoArmorMesh.Add(s_ownerId.ToString() + ":" + (soulId ?? "")))
            {
                // A-4/A-5：计数器只算本函数新增的防具（不再遍历含武器的合并集 into）；去重键只在真正
                // 「扫过但一个防具都没识别到」时占用。该角色当前没有独立 mesh 的防具配件（原版常见：
                // 防具只换 body 材质）。一次性 Info，便于端内对账。
                DouluoPlugin.Log.LogInfo("[WeaponGlow] Visual 子树未识别到独立防具 mesh（原版防具多为 body 材质替换），"
                    + "护甲档光膜可能不可见 soulId=" + (soulId ?? "") + " scanned=" + scanned);
            }
        }

        private static Transform FindVisualRoot(Player player)
        {
            if (player == null) return null;
            Transform t = player.transform.Find("Visual");
            return t;
        }

        // 防具候选判定：先剔身体关键词，再命中防具白名单（顺序不可颠倒）
        private static bool IsArmorCandidate(Renderer r)
        {
            if (r == null || r.gameObject == null) return false;
            string n = r.gameObject.name;
            if (string.IsNullOrEmpty(n)) return false;
            n = n.ToLowerInvariant();
            for (int i = 0; i < s_bodyNameHints.Length; i++)
            {
                if (n.Contains(s_bodyNameHints[i])) return false;
            }
            for (int i = 0; i < s_armorNameHints.Length; i++)
            {
                if (n.Contains(s_armorNameHints[i])) return true;
            }
            return false;
        }

        // ---------- 一次性日志 ----------

        private static void LogUnsupportedShaderOnce(Material mat)
        {
            string shaderName = mat != null && mat.shader != null ? mat.shader.name : "null";
            if (s_warnedShaders.Add(shaderName))
            {
                DouluoPlugin.Log.LogWarning("[WeaponGlow] shader 无 _EmissionColor/_Color/_SkinColor，该武器槽不贴光膜 shader="
                    + shaderName);
            }
        }
    }
}
