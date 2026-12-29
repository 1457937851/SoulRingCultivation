using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 联机表现 C · Wave 2 · 批 B：弹道视觉单源（本地 SpawnSingle 与远端 DdRemoteProjectile 共用）。
    //
    // 从 `DdPrimitiveProjectile.SpawnSingle` 的「只做外观、不吃 ctx / gameplay」那一段原样抽出：
    //   优先级 = 白名单原版投射物 prefab → 白名单原版武器 prefab → 程序化（月牙 / 双月牙 / 枪尖 / 球）→ 剑造型；
    //   缩放只在根节点设一次（子节点继承）；材质统一 `ProcAssets.GetRangeWireMaterial(color)`。
    // 本类**不碰 gameplay**：不设碰撞、不挂 `DdPrimitiveProjectile`、不登记 `DdEntityHandleRuntime`。
    // ============================================================================================

    /// <summary>纯外观配方（数据）：由本地 / 远端各自填好，<see cref="SkillProjectileVisualBuilder"/> 消费。</summary>
    public struct ProjectileVisualSpec
    {
        /// <summary>材质色（线框材质基色）。</summary>
        public Color Color;
        /// <summary>表现缩放（已钳）。</summary>
        public float VfxScale;
        /// <summary>Core <see cref="ProjectileVisualShape"/>（0..5）。</summary>
        public int Shape;
        /// <summary>原版投射物 prefab 名（已白名单归一；"" = 无）。</summary>
        public string Prefab;
        /// <summary>原版武器 prefab 名（已白名单归一；"" = 无）。</summary>
        public string WeaponPrefab;
        /// <summary>武器模型缩放（已过 <see cref="SkillProjectileExtras.ResolveWeaponScale"/>）。</summary>
        public float WeaponScale;
        /// <summary>launch 弧形初始滚转（度）。</summary>
        public float RollDeg;
        /// <summary>launch 月牙基础站侧立（Ry 90）开关。</summary>
        public bool ApplyBaseSpin;
        /// <summary>是否挂第二片月牙网格（X 交叉码）。</summary>
        public bool HasSecondBlade;
        /// <summary>第二片滚转角（度；仅 HasSecondBlade 生效）。</summary>
        public float SecondRollDeg;
        /// <summary>仅 Shape==Sword 的兜底武器选择用（本地传 SoulState.Local?.SoulId；远端传 ReadVisualZdo(caster).SoulId）。</summary>
        public string CasterSoulId;
        /// <summary>可选偏航（Wave 2 未使用，留字段位）。</summary>
        public float SpinYawDeg;
    }

    /// <summary>弹道视觉构建单源（见文件头）。</summary>
    public static class SkillProjectileVisualBuilder
    {
        private static readonly HashSet<string> s_loggedSecondBlade = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>单源入口：挂好造型到 <paramref name="root"/>，并把本方法创建的实例材质交给 out 供销毁回收。</summary>
        public static bool BuildProjectileVisual(GameObject root, ProjectileVisualSpec spec, out Material createdMat)
        {
            bool viaPrefab;
            bool viaWeapon;
            return BuildProjectileVisual(root, spec, out createdMat, out viaPrefab, out viaWeapon);
        }

        /// <summary>
        /// 同上，额外回报「最终是不是靠哪条原版克隆挂上的」：本地 `SpawnSingle` 用它维持造型来源日志记账
        /// （csv / mechanic / procedural 三档），远端不关心可调 3 参重载。
        /// </summary>
        public static bool BuildProjectileVisual(
            GameObject root,
            ProjectileVisualSpec spec,
            out Material createdMat,
            out bool viaPrefab,
            out bool viaWeapon)
        {
            createdMat = null;
            viaPrefab = false;
            viaWeapon = false;
            if (root == null) return false;

            // 统一线框材质（UV 无关）：月牙 / 枪尖无 UV，带贴图的兜底粒子材质会整件透明（端内「月牙看不到」根因）；
            // 球分支只是变均匀色，无副作用。与原 SpawnSingle 同一时点创建（即使走了原版克隆也照旧创建，行为逐位同）。
            Material mat = ProcAssets.GetRangeWireMaterial(spec.Color);
            createdMat = mat;

            float vfxScale = spec.VfxScale;
            int shape = ProjectileVisualShape.Normalize(spec.Shape);

            if (shape == ProjectileVisualShape.Sword)
            {
                // 飞剑 / 聚剑 / 环绕齐射：只借「原版武器模型 / 武魂兜底」造型，不吃本机手持武器
                // （远端不得克隆接收端玩家的手持武器与接收端魂师）；weaponPrefab 由 CreateSwordVisual 内部
                // 走白名单钉死分支消费（与本地 SpawnOne / OrbitVolleyBurst.Init 同一条造型链）。
                SkillProjectiles.CreateSwordVisual(
                    root.transform, spec.Color, spec.WeaponScale, spec.WeaponPrefab ?? "", spec.CasterSoulId ?? "", false);
                return true;
            }

            // 造型优先级与原 SpawnSingle 逐位一致：投射物 prefab → 武器 prefab → 程序化
            string prefab = spec.Prefab ?? "";
            bool vanillaVisual = prefab.Length > 0
                && SkillProjectiles.AttachVanillaProjectileVisual(root.transform, prefab, spec.Color);
            viaPrefab = vanillaVisual;
            if (!vanillaVisual && !string.IsNullOrEmpty(spec.WeaponPrefab))
            {
                vanillaVisual = SkillProjectiles.AttachVanillaWeaponVisual(root.transform, spec.WeaponPrefab, spec.Color);
                if (vanillaVisual) viaWeapon = true;
            }

            if (vanillaVisual)
            {
                // 原版克隆件：缩放只在根节点应用一次（子节点继承根缩放，防平方倍率）
                root.transform.localScale = Vector3.one * SkillProjectileExtras.ResolveWeaponScale(spec.WeaponScale);
                return true;
            }

            if (shape == ProjectileVisualShape.Crescent || shape == ProjectileVisualShape.CrescentDouble)
            {
                // 月牙网格已按米建好（横向 1.4m / 高 0.5m），缩放只留表现行的 vfxScale
                float cs = Mathf.Clamp(vfxScale, 0.8f, 1.8f);
                root.transform.localScale = Vector3.one * cs;
                var mf = root.AddComponent<MeshFilter>();
                if (shape == ProjectileVisualShape.CrescentDouble)
                {
                    // X 交叉码：同一弹体挂两片弧带网格（同一张网格的第二个子网格），命中只判一次
                    Quaternion baseFirst = Quaternion.Euler(0f, SkillQiGeometryRules.BaseSpinYDeg, 0f);
                    Quaternion localFirst = Quaternion.Euler(0f, 0f, spec.RollDeg) * baseFirst;
                    Quaternion localSecond = Quaternion.Euler(0f, 0f, spec.SecondRollDeg) * baseFirst;
                    mf.sharedMesh = SkillProjectiles.GetOrCreateDoubleCrescentMesh(
                        Quaternion.Inverse(localFirst) * localSecond);
                    LogSecondBladeOnce(spec.RollDeg, spec.SecondRollDeg);
                }
                else
                {
                    mf.sharedMesh = SkillProjectiles.GetOrCreateCrescentMesh();
                }
                var mr = root.AddComponent<MeshRenderer>();
                if (mat != null) mr.sharedMaterial = mat;
                return true;
            }

            if (shape == ProjectileVisualShape.LanceTip)
            {
                float ls = Mathf.Clamp(vfxScale, 0.8f, 1.8f);
                root.transform.localScale = new Vector3(0.55f * ls, 0.55f * ls, 1.35f * ls);
                var mf = root.AddComponent<MeshFilter>();
                mf.sharedMesh = ProcAssets.GetOrCreateLanceTipMesh();
                var mr = root.AddComponent<MeshRenderer>();
                if (mat != null) mr.sharedMaterial = mat;
                return true;
            }

            // Sphere / SphereBig：程序化球（溅射大球 0.28 半径 / 普通小球 0.20）
            bool isSplash = shape == ProjectileVisualShape.SphereBig;
            var vis = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Collider colComp = vis.GetComponent<Collider>();
            if (colComp != null) UnityEngine.Object.Destroy(colComp);
            vis.name = "visual";
            vis.transform.SetParent(root.transform, false);
            vis.transform.localScale = Vector3.one * ((isSplash ? 0.28f : 0.20f) * Mathf.Clamp(vfxScale, 0.8f, 1.6f));
            var r = vis.GetComponent<Renderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
            return true;
        }

        /// <summary>
        /// X 交叉码的「一道剑气」双片网格只报一次（与改造前 <c>DdPrimitiveProjectile.LogSecondBladeOnce</c> 逐字同口径：
        /// 先判 Log 再占去重槽）。
        /// </summary>
        private static void LogSecondBladeOnce(float firstRollDeg, float secondRollDeg)
        {
            if (DouluoPlugin.Log == null) return;
            string first = firstRollDeg.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            string second = secondRollDeg.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            if (!s_loggedSecondBlade.Add(first + "|" + second)) return;
            DouluoPlugin.Log.LogInfo("[LaunchQi] 交叉剑气：同一弹体挂两片弧带网格（首片 " + first + "° / 次片 " + second
                + "°交叉），命中只判一次、不消费 count");
        }
    }
}
