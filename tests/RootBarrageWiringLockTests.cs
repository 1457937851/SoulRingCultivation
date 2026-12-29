using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    // m12「原版根刺弹幕直放」· 生产接线源码锁（宿主程序集引用 Unity，测试项目只能读源码，本仓库既有范式）。
    //
    // **每条锁的写法统一为「谓词 + 变异真红」**（照 m11 `VanillaBeamWiringLockTests` 同范式）：把判据抽成纯谓词，
    // 同一谓词既跑正本（Assert.True）、也跑**变异本**（Assert.False），并先自证变异真的发生。判据写空/写反会立刻露馅。
    //
    // 锁面：
    //   ① DispatchVolley 分支顺序 skyStrike → beam → rootBarrage → fan → 旧环状回落，且 rootBarrage 分支真调起驱动；
    //   ①b 借用行兜底真被消费（TryGetPlan(rootBarrage.BorrowSkillId)，非摆设）；
    //   ② Projectile.Setup 调用点唯一且 owner 必传施法者；
    //   ③ HitData.m_skillRaiseAmount = 0f（不涨原版元素魔法等级）；
    //   ④ 销毁一律 ZNetDestroyUtil（禁裸 Object.Destroy / 裸 ZNetScene.Destroy）；
    //   ⑤ 根 ZNetView 不剥（禁 DestroyImmediate / StripNestedNetworkFace / GetComponent<ZNetView>()，正向锚 SetParent 脱离暂存）；
    //   ⑥ **伤害链逐行等价锁**（路径 A 的核心）：`DdRootBarrage.TryBuildShotDamage` 与
    //      `DdVanillaBeam.TryBuildShotDamage` 归一化后**逐行文本相同**（只允许 `VanillaBeamRules` ↔ `RootBarrageRules`
    //      的档名替换与注释差异）+ 两处 `ComputePayloadCoeff(…, 1f, 1f)` 调用形态一致 + 两条运行时互不引用对方档；
    //   ⑦ G5 熔断（catch 带日志 + 置满发数自杀）；
    //   ⑧ 悬空守卫：施法者假 null 双挡（Update 首行 + FireShot 首行），且**全文件零 m_onHit**（根刺无减速、
    //      因而不存在 m11 那种委托悬空面 —— 这条锁就是「别照 m11 抄个 onHit 回来」的守卫）；
    //   ⑨ 起射偏移走 Core 常量（运行时禁写字面量 0.4f）；
    //   ⑩ 散布：两轴 AngleAxis 抖动 + 角度走档内单源（禁运行时字面量角）；
    //   ⑪ 手感回填根刺值：BuildHitData 四行回填 + 漂移诊断真消费 Core 四常量；
    //   ⑫ 零染色：文件内无 Light 组件访问 / 无 Color 构造（尘裁决「保真绿色」）；
    //   ⑬ Core 契约段落存在（「根 ZNetView 绝不能剥」/`suppress_vanilla_ms`）；
    //   ⑪b BuildHitData 逐行等价（唯一允许增行 = WarnFeelDrift(proj) 漂移诊断）；
    //   ⑦b 缺 Projectile 组件同样熔断（与 instantiate-null / catch 两条失败路径一致）；
    //   ⑪c WarnFeelDrift 首检即止（漂移是 prefab 级事实，避免 25 发×4 次无效拼接）；
    //   ⑭ 数据锁：S02_volley 不得再启用空中扇形档（同键两处启用 = 后者永不执行）。
    //
    // 说明：⑬ 是文本存在性锁（守护范式文档不掉），不是行为锁；行为面靠端内验收。
    public sealed class RootBarrageWiringLockTests
    {
        private const string DispatchVolleySignature =
            "public static bool DispatchVolley(Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan plan)";

        private const string FireShotSignature = "private void FireShot()";

        private const string ShotDirectionSignature = "private Vector3 ShotDirection()";

        private const string BuildHitDataSignature = "private HitData BuildHitData(Projectile proj)";

        private const string UpdateSignature = "void Update()";

        private const string TryBuildShotDamageSignature =
            "private static bool TryBuildShotDamage(SoulState soul, SkillPrimitivePlan plan, int burstCount,";

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string RuntimeRaw()
        {
            return ReadSource("src", "RootBarrageRuntime.cs");
        }

        private static string RuntimeCode()
        {
            return SourceLockKit.StripComments(RuntimeRaw());
        }

        private static string VanillaBeamRuntimeCode()
        {
            return SourceLockKit.StripComments(ReadSource("src", "VanillaBeamRuntime.cs"));
        }

        /// <summary>从 m11 光束运行时取方法体（去注释）：用于 BuildHitData 等价锁的对照组。</summary>
        private static string VanillaBeamMethodCode(string signature)
        {
            return SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(ReadSource("src", "VanillaBeamRuntime.cs"), signature));
        }

        private static string DispatchBody()
        {
            return SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(ReadSource("src", "BossMechanicRuntime.cs"), DispatchVolleySignature));
        }

        private static string RuntimeMethodCode(string signature)
        {
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(RuntimeRaw(), signature));
        }

        /// <summary>Core 契约段落**故意不剔注释**（契约本体就写在文档注释里）。</summary>
        private static string CoreRulesCode()
        {
            return ReadSource("src", "Core", "RootBarrageRules.cs");
        }

        private static int CountOf(string haystack, string needle)
        {
            int count = 0;
            int i = 0;
            while (true)
            {
                int at = haystack.IndexOf(needle, i, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                i = at + needle.Length;
            }
        }

        /// <summary>
        /// 逐行等价归一化：把两处方法体压成「无注释、去空白、逐行非空」的文本，且**只允许**档名替换
        /// （`VanillaBeamRules` ↔ `RootBarrageRules`）。行序、判断条件、参数序、拆分口径任何一处不同都会被这一比较抓到。
        /// </summary>
        private static string NormalizeForEquivalence(string methodCode)
        {
            string replaced = methodCode.Replace("VanillaBeamRules", "RootBarrageRules");
            var sb = new StringBuilder();
            string[] lines = replaced.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        // ============================================================================================
        // 判据（谓词）：正本与变异本共用
        // ============================================================================================

        /// <summary>① 分支顺序：skyStrike → beam → rootBarrage → fan → 旧环状回落。</summary>
        private static bool DispatchOrderInvariant(string body)
        {
            int sky = body.IndexOf("if (skyStrike)", StringComparison.Ordinal);
            int beam = body.IndexOf("else if (beam.Enabled)", StringComparison.Ordinal);
            int root = body.IndexOf("else if (rootBarrage.Enabled)", StringComparison.Ordinal);
            int fan = body.IndexOf("else if (fan.Enabled)", StringComparison.Ordinal);
            int fallback = body.IndexOf("DdNovaRing.Spawn(", StringComparison.Ordinal);
            bool wired = body.Contains("DdRootBarrage.Spawn(caster, soul, plan, center, rootBarrage)")
                && body.Contains("RootBarrageRules.RootBarrageProfileFor(spec.Key)");
            return wired && sky >= 0 && beam > sky && root > beam && fan > root && fallback > fan;
        }

        /// <summary>①b 借用兜底：plan==null 时按 rootBarrage 档 BorrowSkillId 自行解析（真消费）。</summary>
        private static bool BorrowFallbackInvariant(string body)
        {
            return body.Contains("plan == null && rootBarrage.Enabled")
                && body.Contains("SkillPrimitiveRunner.TryGetPlan(rootBarrage.BorrowSkillId");
        }

        /// <summary>② Setup 唯一 + owner 必传施法者。</summary>
        private static bool SetupOwnerInvariant(string code)
        {
            return CountOf(code, ".Setup(") == 1
                && code.Contains("proj.Setup(_caster, shotDir * _profile.Speed, -1f, hit, null, null);");
        }

        /// <summary>③ 不涨原版元素魔法等级。</summary>
        private static bool SkillRaiseInvariant(string code)
        {
            return code.Contains("hit.m_skillRaiseAmount = 0f;")
                && code.Contains("hit.m_hitType = HitData.HitType.PlayerHit;")
                && code.Contains("hit.m_skill = Skills.SkillType.ElementalMagic;")
                && code.Contains("hit.SetAttacker(_caster);");
        }

        /// <summary>④ 销毁链：FireShot 走 ZNetDestroyUtil 双件套，且文件级无裸销毁。</summary>
        private static bool DestroyChainInvariant(string fileCode, string fireShotBody)
        {
            bool shot = fireShotBody.Contains("ZNetDestroyUtil.ScheduleDestroyTree(go, RootBarrageRules.BackupLifetimeSeconds);")
                && fireShotBody.Contains("ZNetDestroyUtil.SafeDestroyZNetTree(staging);")
                && !fireShotBody.Contains("Object.Destroy")
                && !fireShotBody.Contains("ZNetScene.instance.Destroy");
            bool file = !fileCode.Contains("Object.Destroy") && !fileCode.Contains("ZNetScene.instance.Destroy");
            return shot && file;
        }

        /// <summary>⑤ 根 ZNetView 不剥 + 正向锚「脱离非激活暂存」激活。</summary>
        private static bool RootNViewInvariant(string code)
        {
            return !code.Contains("DestroyImmediate")
                && !code.Contains("StripNestedNetworkFace")
                && !code.Contains("GetComponent<ZNetView>()")
                && code.Contains("go.transform.SetParent(null, true);");
        }

        /// <summary>
        /// ⑥b **伤害链单源**（m17 泛化债收敛）：六载体宿主的「CSV 属性链」已收成 Core 内核
        /// <see cref="VanillaCarrierDoseRules"/> + 插件薄胶水 `src/DdVanillaCarrierDamage.cs` ⇒
        /// 调用形态全仓只有**一处**：胶水里恰好一次
        /// `ComputePayloadCoeff(p.Scale, p.Ratio, 1f, 1f)`（交付倍率恒 1）+ 一次 `ComputeSkillDamage`（参数序固定）
        /// + `WriteDamage` 累加，且胶水只消费 `damage` 块。
        /// 已迁走的宿主里**一处都不许有**（宿主再长出一份算术即判红）——
        /// 判据由旧「三处逐字相等」升级为「全仓只有一处」，覆盖面随迁移宿主数增长，不再靠逐行比对维持。
        /// </summary>
        private static bool KernelArithmeticSingleSourceInvariant(string[] migratedHostCodes, string glueCode)
        {
            if (string.IsNullOrEmpty(glueCode) || migratedHostCodes == null) return false;
            if (CountOf(glueCode, "SkillPayloadScaleRules.ComputePayloadCoeff(p.Scale, p.Ratio, 1f, 1f)") != 1) return false;
            if (CountOf(glueCode, "CombatDamageApplier.ComputeSkillDamage(") != 1) return false;
            if (CountOf(glueCode, "CombatDamageApplier.WriteDamage(scratch, parts[i])") != 1) return false;
            // R3a2：内核不再有 secondary 分量（secondary_type/secondary_ratio 键机制已删）
            if (!glueCode.Contains("plan, coeff, primaryType, index)")) return false;
            if (!glueCode.Contains("p.Kind != SkillPayloadKind.Damage")) return false;
            for (int i = 0; i < migratedHostCodes.Length; i++)
            {
                string host = migratedHostCodes[i];
                if (string.IsNullOrEmpty(host)) return false;
                if (host.Contains("ComputePayloadCoeff")) return false;
                if (host.Contains("ComputeSkillDamage")) return false;
                if (host.Contains("WriteDamage")) return false;
            }
            return true;
        }

        /// <summary>
        /// 已迁走（伤害链已交给内核）的宿主源码（去注释）。m17 逐片追加：片2 冰刺雨、片3 酸液、
        /// 片4 毒云/新星、片5 根刺/光束——全集六份。
        /// </summary>
        private static string[] MigratedHostCodes()
        {
            return new[]
            {
                SourceLockKit.StripComments(ReadSource("src", "FrozenKingSpikeRuntime.cs")),
                SourceLockKit.StripComments(ReadSource("src", "QueenSpitRuntime.cs")),
                SourceLockKit.StripComments(ReadSource("src", "VanillaAoeCloudRuntime.cs")),
                SourceLockKit.StripComments(ReadSource("src", "VanillaNovaRuntime.cs")),
                SourceLockKit.StripComments(ReadSource("src", "RootBarrageRuntime.cs")),
                SourceLockKit.StripComments(ReadSource("src", "VanillaBeamRuntime.cs"))
            };
        }

        private static string KernelGlueCode()
        {
            return SourceLockKit.StripComments(ReadSource("src", "DdVanillaCarrierDamage.cs"));
        }

        private static bool KernelArithmeticSingleSourceInvariant()
        {
            return KernelArithmeticSingleSourceInvariant(MigratedHostCodes(), KernelGlueCode());
        }

        /// <summary>第三份实现（毒云）源码（去注释），供等价锁/变异锁取文本。</summary>
        private static string AoeCloudRuntimeCode()
        {
            return SourceLockKit.StripComments(ReadSource("src", "VanillaAoeCloudRuntime.cs"));
        }

        /// <summary>⑦ G5 熔断。</summary>
        private static bool FuseInvariant(string fireShotBody)
        {
            return fireShotBody.Contains("catch (Exception e)")
                && fireShotBody.Contains("_shotsFired = _profile.BurstCount;")
                && fireShotBody.Contains("LogWarning(");
        }

        /// <summary>⑧ 施法者假 null 双挡 + 全文件零 m_onHit（根刺无减速）。</summary>
        private static bool DanglingGuardInvariant(string fileCode, string updateBody, string fireShotBody)
        {
            int updateGuard = updateBody.IndexOf("if (_caster == null || _caster.IsDead())", StringComparison.Ordinal);
            int shotGuard = fireShotBody.IndexOf("if (_caster == null) return;", StringComparison.Ordinal);
            return updateGuard >= 0 && shotGuard >= 0
                && !fileCode.Contains("m_onHit")
                && !fileCode.Contains("ApplySlow");
        }

        /// <summary>⑨ 起射偏移走 Core 常量，运行时禁写裸字面量。</summary>
        private static bool LaunchOffsetInvariant(string code)
        {
            return code.Contains("_dir * RootBarrageRules.LaunchOffsetMeters")
                && !code.Contains("* 0.4f");
        }

        /// <summary>⑩ 散布两轴 + 角度单源（档内 SpreadDegrees），禁运行时字面量角。</summary>
        private static bool SpreadInvariant(string code, string shotDirectionBody)
        {
            bool sourced = shotDirectionBody.Contains("float spread = _profile.SpreadDegrees;")
                && shotDirectionBody.Contains("Quaternion.AngleAxis(UnityEngine.Random.Range(-spread, spread), pitchAxis)")
                && shotDirectionBody.Contains("Quaternion.AngleAxis(UnityEngine.Random.Range(-spread, spread), Vector3.up)")
                && shotDirectionBody.Contains("Vector3.Cross(dir, Vector3.up)");
            bool noLiteral = !shotDirectionBody.Contains("Random.Range(-4f") && !shotDirectionBody.Contains("Random.Range(-10f");
            bool used = code.Contains("Vector3 shotDir = ShotDirection();");
            return sourced && noLiteral && used;
        }

        /// <summary>⑪ 手感回填根刺值 + 漂移诊断真消费 Core 四常量。</summary>
        private static bool FeelBackfillInvariant(string code, string buildHitDataBody)
        {
            bool backfill = buildHitDataBody.Contains("hit.m_pushForce = proj.m_attackForce;")
                && buildHitDataBody.Contains("hit.m_blockable = proj.m_blockable;")
                && buildHitDataBody.Contains("hit.m_dodgeable = proj.m_dodgeable;")
                && buildHitDataBody.Contains("hit.m_backstabBonus = proj.m_backstabBonus;")
                && buildHitDataBody.Contains("WarnFeelDrift(proj);");
            bool consumes = code.Contains("RootBarrageRules.VanillaAttackForce")
                && code.Contains("RootBarrageRules.VanillaBlockable")
                && code.Contains("RootBarrageRules.VanillaDodgeable")
                && code.Contains("RootBarrageRules.VanillaBackstabBonus");
            // 反证：不得把推力写死成 m11 光束的 40
            bool notBeamForce = !buildHitDataBody.Contains("m_pushForce = 40f");
            return backfill && consumes && notBeamForce;
        }

        /// <summary>⑫ 零染色：文件内无 Light 组件访问 / 无 Color 构造。</summary>
        private static bool NoTintInvariant(string code)
        {
            return !code.Contains("GetComponentsInChildren<Light>")
                && !code.Contains("light.color")
                && !code.Contains("new Color(")
                && !code.Contains("LightType");
        }

        /// <summary>⑥b BuildHitData 逐行等价：唯一允许的增行 = <c>WarnFeelDrift(proj);</c>（漂移诊断）。</summary>
        private static bool BuildHitDataEquivalent(string barrageBody, string beamBody)
        {
            if (barrageBody == null || beamBody == null) return false;
            string a = NormalizeForEquivalence(barrageBody);
            string b = NormalizeForEquivalence(beamBody);
            if (a.Length < 300 || b.Length < 300) return false;   // 自证「非空对空」
            string stripped = a.Replace("WarnFeelDrift(proj);\n", "");
            // 自证允许差异那一行确实存在（否则「允许增行」白名单是空口）
            if (stripped.Length >= a.Length) return false;
            return string.Equals(stripped, b, StringComparison.Ordinal);
        }

        /// <summary>⑦b 缺 Projectile 组件同样熔断：置满发数必须落在「告警之后、return 之前」。</summary>
        private static bool MissingProjectileFusesInvariant(string fireShotBody)
        {
            int at = fireShotBody.IndexOf("WarnOnce(\"no-projectile\"", StringComparison.Ordinal);
            if (at < 0) return false;
            int fuse = fireShotBody.IndexOf("_shotsFired = _profile.BurstCount;", at, StringComparison.Ordinal);
            int ret = fireShotBody.IndexOf("return;", at, StringComparison.Ordinal);
            return fuse > at && ret > fuse;
        }

        /// <summary>⑪c WarnFeelDrift 首检即止：守卫 → 置位 → 才开始逐字段比对。</summary>
        private static bool FeelDriftFirstCheckInvariant(string fileCode, string warnBody)
        {
            int guard = warnBody.IndexOf("if (proj == null || s_feelDriftChecked) return;", StringComparison.Ordinal);
            int set = warnBody.IndexOf("s_feelDriftChecked = true;", StringComparison.Ordinal);
            int firstCompare = warnBody.IndexOf("proj.m_blockable != RootBarrageRules.VanillaBlockable", StringComparison.Ordinal);
            return fileCode.Contains("private static bool s_feelDriftChecked;")
                && guard >= 0 && set > guard && firstCompare > set;
        }

        /// <summary>⑬ Core 契约段落（文本存在性锁）。</summary>
        private static bool CoreContractInvariant(string coreCode)
        {
            return coreCode.Contains("根 ZNetView 绝不能剥")
                && coreCode.Contains("suppress_vanilla_ms");
        }

        // ============================================================================================
        // ① 分派接线与顺序
        // ============================================================================================

        [Fact]
        public void DispatchVolley_RootBarrageBranch_SitsBetweenBeamAndFan()
        {
            Assert.True(DispatchOrderInvariant(DispatchBody()),
                "DispatchVolley 分支顺序必须是 skyStrike → beam → rootBarrage → fan → 旧环状回落，且 rootBarrage 分支真调起 DdRootBarrage");
        }

        [Fact]
        public void DispatchVolley_RootBarrageAfterFan_Mutation_IsCaughtByLock()
        {
            // 变异：把 rootBarrage 分支整段搬到 fan 之后（顺序颠倒 ⇒ fan 先命中，根刺档永不执行）
            string body = DispatchBody();
            int rootAt = body.IndexOf("else if (rootBarrage.Enabled)", StringComparison.Ordinal);
            int fanAt = body.IndexOf("else if (fan.Enabled)", StringComparison.Ordinal);
            Assert.True(rootAt >= 0 && fanAt > rootAt);
            string mutated = body.Substring(0, rootAt) + body.Substring(fanAt) + body.Substring(rootAt, fanAt - rootAt);

            Assert.Contains("else if (rootBarrage.Enabled)", mutated);   // 自证变异真的发生（分支还在，只是位置变了）
            Assert.False(DispatchOrderInvariant(mutated), "顺序颠倒后锁必须判红");
        }

        [Fact]
        public void DispatchVolley_BorrowFallback_IsReallyConsumed()
        {
            Assert.True(BorrowFallbackInvariant(DispatchBody()),
                "plan==null 时必须按档内 BorrowSkillId 自行 TryGetPlan 兜底（否则 BorrowSkillId 就是写了没人消费的断环）");
        }

        [Fact]
        public void DispatchVolley_BorrowFallback_Mutation_IsCaughtByLock()
        {
            string body = DispatchBody();
            string mutated = body.Replace("SkillPrimitiveRunner.TryGetPlan(rootBarrage.BorrowSkillId", "Ignore(rootBarrage.BorrowSkillId");

            Assert.DoesNotContain("SkillPrimitiveRunner.TryGetPlan(rootBarrage.BorrowSkillId", mutated);   // 自证变异真的发生
            Assert.False(BorrowFallbackInvariant(mutated), "删掉借用行兜底后锁必须判红");
        }

        // ============================================================================================
        // ② / ③ Setup 与「不涨原版等级」
        // ============================================================================================

        [Fact]
        public void ProjectileSetup_IsCalledOnce_WithCasterAsOwner()
        {
            Assert.True(SetupOwnerInvariant(RuntimeCode()));
        }

        [Fact]
        public void ProjectileSetup_OwnerNull_Mutation_IsCaughtByLock()
        {
            string code = RuntimeCode();
            string mutated = code.Replace("proj.Setup(_caster,", "proj.Setup(null,");

            Assert.DoesNotContain("proj.Setup(_caster,", mutated);        // 自证变异真的发生
            Assert.False(SetupOwnerInvariant(mutated), "owner=null 必须被锁判红");
        }

        [Fact]
        public void HitData_DoesNotRaiseVanillaSkillLevel()
        {
            Assert.True(SkillRaiseInvariant(RuntimeCode()));
        }

        [Fact]
        public void HitData_SkillRaiseAmountOne_Mutation_IsCaughtByLock()
        {
            string code = RuntimeCode();
            string mutated = code.Replace("hit.m_skillRaiseAmount = 0f;", "hit.m_skillRaiseAmount = 1f;");

            Assert.DoesNotContain("hit.m_skillRaiseAmount = 0f;", mutated);   // 自证变异真的发生
            Assert.False(SkillRaiseInvariant(mutated), "改成 1f 必须被锁判红");
        }

        // ============================================================================================
        // ④ 销毁链
        // ============================================================================================

        [Fact]
        public void FireShot_DestroysThroughZNetDestroyUtil_NeverBareDestroy()
        {
            Assert.True(DestroyChainInvariant(RuntimeCode(), RuntimeMethodCode(FireShotSignature)));
            // 驱动自身（无 ZNetView 的纯本地调度器）仍走裸 Destroy(gameObject)，与 DdVolleyFan / DdVanillaBeam 同口径
            Assert.Equal(2, CountOf(RuntimeCode(), "Destroy(gameObject);"));
        }

        [Fact]
        public void FireShot_BareDestroy_Mutation_IsCaughtByLock()
        {
            string body = RuntimeMethodCode(FireShotSignature);
            string mutated = body.Replace("ZNetDestroyUtil.ScheduleDestroyTree(go,",
                "ZNetScene.instance.Destroy(go); ZNetDestroyUtil.ScheduleDestroyTree(go,");

            Assert.Contains("ZNetScene.instance.Destroy", mutated);       // 自证变异真的发生
            Assert.False(DestroyChainInvariant(RuntimeCode(), mutated), "裸 ZNetScene.Destroy 必须被锁判红");
        }

        // ============================================================================================
        // ⑤ 根 ZNetView 不剥（+ 两条变异：退回暂存父节点 / 抄陨石摘网络面）
        // ============================================================================================

        [Fact]
        public void RootZNetView_IsNeverStripped()
        {
            Assert.True(RootNViewInvariant(RuntimeCode()));
            Assert.Contains("根 ZNetView 绝不能剥", CoreRulesCode());
        }

        [Fact]
        public void RootZNetView_KeepStagingParent_Mutation_IsCaughtByLock()
        {
            string code = RuntimeCode();
            string mutated = code.Replace("go.transform.SetParent(null, true);",
                "go.transform.SetParent(staging.transform, true);");

            Assert.DoesNotContain("go.transform.SetParent(null, true);", mutated);   // 自证变异真的发生
            Assert.False(RootNViewInvariant(mutated), "保留暂存父节点（不激活）必须被锁判红");
        }

        [Fact]
        public void RootZNetView_StripNestedNetworkFace_Mutation_IsCaughtByLock()
        {
            string code = RuntimeCode();
            string mutated = code.Replace("go.transform.SetParent(null, true);",
                "MeteorFireballSync.StripNestedNetworkFace(go);\n                go.transform.SetParent(null, true);");

            Assert.Contains("StripNestedNetworkFace", mutated);          // 自证变异真的发生
            Assert.False(RootNViewInvariant(mutated), "剥网络面必须被锁判红");
        }

        // ============================================================================================
        // ⑥ 伤害链单源（m17：逐行等价锁已删，换「内核唯一 + 宿主薄调用」）
        // ============================================================================================

        [Fact]
        public void RootBarrage_DamageChain_DelegatesToSharedKernel_ThinCall()
        {
            // m17 泛化债收敛：根刺不再自己写一份注入链（旧锁 TryBuildShotDamage_IsLineByLineEquivalentToVanillaBeam
            // 钉的「与光束逐行同构」升级为「六份共用同一份 Core 内核」）—— 等价锁删掉，换本薄调用锁：
            // 宿主只剩一次 DdVanillaCarrierDamage.TryBuildDose，六个参数（发数形参 / 档内发数 / 倍率 / 次序 / 命名 / 告警）
            // 全对；一切算术（ComputePayloadCoeff / ComputeSkillDamage / WriteDamage / splitScale / 单发换算）不许回流。
            string body = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(RuntimeRaw(), TryBuildShotDamageSignature));
            Assert.True(ThinKernelDelegationInvariant(body));
            Assert.True(KernelArithmeticSingleSourceInvariant());
        }

        [Fact]
        public void RootBarrage_DamageChain_OrderingDrift_Mutation_IsCaughtByLock()
        {
            // 变异：把次序改成「先乘后除」（位级不等 ⇒ 单发 ULP 漂移；位级证据见 VanillaCarrierDoseRulesTests 两序锁）
            string body = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(RuntimeRaw(), TryBuildShotDamageSignature));
            string mutated = body.Replace("false, VanillaCarrierDoseNaming.PerShot", "true, VanillaCarrierDoseNaming.PerShot");

            Assert.Contains("true, VanillaCarrierDoseNaming.PerShot", mutated);   // 自证变异真的发生
            Assert.False(ThinKernelDelegationInvariant(mutated), "次序漂移必须被薄调用锁判红");
        }

        [Fact]
        public void RootBarrage_DamageChain_OwnArithmetic_Mutation_IsCaughtByLock()
        {
            // 变异：宿主自己再算一份 splitScale（= 旧双写复发）
            string body = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(RuntimeRaw(), TryBuildShotDamageSignature));
            string mutated = body.Replace("WarnOnce, out damage", "float splitScale = perShot / planTotal; WarnOnce, out damage");

            Assert.Contains("splitScale", mutated);   // 自证变异真的发生
            Assert.False(ThinKernelDelegationInvariant(mutated), "宿主回写一份算术必须被薄调用锁判红");
        }

        /// <summary>
        /// 薄调用谓词（m17）：恰好一次内核调用、六个参数全对，且**任何算术/写伤害口都不在本体内**。
        /// 多行调用逐行比对（每行单独 Contains），避免缩进/换行差异造成的假红。
        /// </summary>
        private static bool ThinKernelDelegationInvariant(string methodBody)
        {
            if (string.IsNullOrEmpty(methodBody)) return false;
            return CountOf(methodBody, "DdVanillaCarrierDamage.TryBuildDose(") == 1
                && methodBody.Contains("soul, plan, burstCount, RootBarrageRules.BurstCount,")
                && methodBody.Contains("RootBarrageRules.TotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerShot,")
                && methodBody.Contains("WarnOnce, out damage, out planTotal, out perShot")
                && !methodBody.Contains("ComputePayloadCoeff")
                && !methodBody.Contains("ComputeSkillDamage")
                && !methodBody.Contains("WriteDamage")
                && !methodBody.Contains("splitScale")
                && !methodBody.Contains("PerShotDamage");
        }

        [Fact]
        public void KernelGlue_DeliveryCoeffDrift_Mutation_IsCaughtByLock()
        {
            // 变异：把手写交付倍率改成 0.5（旧「两处各写一份」最怕的静默漂移，现在只可能发生在胶水里）
            string mutated = KernelGlueCode().Replace(
                "ComputePayloadCoeff(p.Scale, p.Ratio, 1f, 1f)",
                "ComputePayloadCoeff(p.Scale, p.Ratio, 0.5f, 1f)");

            Assert.DoesNotContain("ComputePayloadCoeff(p.Scale, p.Ratio, 1f, 1f)", mutated);   // 自证变异真的发生
            Assert.False(KernelArithmeticSingleSourceInvariant(MigratedHostCodes(), mutated),
                "胶水交付倍率漂移必须被单源锁判红");
        }

        [Fact]
        public void AoeCloud_OwnArithmetic_Mutation_IsCaughtByLock()
        {
            // 变异：毒云宿主自己又把属性链写回来（= 迁移回流），单源锁必须判红
            string mutated = AoeCloudRuntimeCode() + "\n// injected\nstatic float Dirty(PayloadPlan p) { return SkillPayloadScaleRules.ComputePayloadCoeff(p.Scale, p.Ratio, 1f, 1f); }";

            Assert.Contains("ComputePayloadCoeff", mutated);   // 自证变异真的发生
            string[] hosts = MigratedHostCodes();
            hosts[2] = mutated;   // MigratedHostCodes()[2] = 毒云
            Assert.False(KernelArithmeticSingleSourceInvariant(hosts, KernelGlueCode()),
                "毒云宿主回写算术必须被单源锁判红");
        }

        [Fact]
        public void KernelGlue_WriteDamageReplaced_Mutation_IsCaughtByLock()
        {
            // 变异：胶水改用别的写伤害口（= 链径分叉），单源锁必须判红
            string mutated = KernelGlueCode().Replace(
                "CombatDamageApplier.WriteDamage(scratch, parts[i]);",
                "scratch.m_damage = scratch.m_damage;");
            Assert.DoesNotContain("CombatDamageApplier.WriteDamage(scratch, parts[i]);", mutated);
            Assert.False(KernelArithmeticSingleSourceInvariant(MigratedHostCodes(), mutated),
                "胶水丢掉 WriteDamage 累加必须被单源锁判红");
        }

        [Fact]
        public void KernelGlue_PayloadOrderDrift_Mutation_IsCaughtByLock()
        {
            // 变异：把 ComputeSkillDamage 的 (coeff, primaryType) 参数序换掉（语义级漂移）。
            // R3a2：副类型两参已随 secondary_* 键删除 ⇒ 变异面缩到主类型与前一位。
            string mutated = KernelGlueCode().Replace(
                "plan, coeff, primaryType, index)",
                "plan, primaryType, coeff, index)");

            Assert.DoesNotContain("plan, coeff, primaryType, index)", mutated);   // 自证变异真的发生
            Assert.False(KernelArithmeticSingleSourceInvariant(MigratedHostCodes(), mutated),
                "胶水参数序漂移必须被单源锁判红");
        }

        [Fact]
        public void RootBarrage_DamageChain_BalanceMultiplier_ComesFromRootBarrageRules()
        {
            // 5 倍口径取自本档单源（不是 m11 的 VanillaBeamRules.TotalPlanMultiplier=3）
            string code = RuntimeCode();
            Assert.Contains("RootBarrageRules.TotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerShot", code);
            Assert.DoesNotContain("VanillaBeamRules.TotalPlanMultiplier", code);
            Assert.Contains("RootBarrageRules.BurstCount,", code);
        }

        // ============================================================================================
        // ⑦ 熔断 / ⑧ 悬空守卫 / ⑨ 常量 / ⑩ 散布 / ⑪ 手感
        // ============================================================================================

        [Fact]
        public void FireShot_FailureFuse_StopsBurstLoop()
        {
            Assert.True(FuseInvariant(RuntimeMethodCode(FireShotSignature)));
        }

        [Fact]
        public void FireShot_FailureFuse_Mutation_IsCaughtByLock()
        {
            string body = RuntimeMethodCode(FireShotSignature);
            string mutated = body.Replace("_shotsFired = _profile.BurstCount;", "_shotsFired = _shotsFired;");

            Assert.DoesNotContain("_shotsFired = _profile.BurstCount;", mutated);   // 自证变异真的发生
            Assert.False(FuseInvariant(mutated), "不熔断（保留逐发重试）必须被锁判红");
        }

        [Fact]
        public void CasterDeath_GuardsInUpdateAndFireShot_NeverRegistersOnHit()
        {
            string code = RuntimeCode();
            Assert.True(DanglingGuardInvariant(code, RuntimeMethodCode(UpdateSignature), RuntimeMethodCode(FireShotSignature)),
                "施法者失效必须在 Update 与 FireShot 双挡；且根刺不减速 ⇒ 全文件不得出现 m_onHit / ApplySlow");
        }

        [Fact]
        public void FireShot_CasterGuardRemoved_Mutation_IsCaughtByLock()
        {
            string body = RuntimeMethodCode(FireShotSignature);
            string mutated = body.Replace("if (_caster == null) return;", "if (false) return;");

            Assert.DoesNotContain("if (_caster == null) return;", mutated);   // 自证变异真的发生
            Assert.False(DanglingGuardInvariant(RuntimeCode(), RuntimeMethodCode(UpdateSignature), mutated),
                "删掉施法者守卫必须被锁判红");
        }

        [Fact]
        public void OnHitSlow_CopiedBackFromBeam_Mutation_IsCaughtByLock()
        {
            // 变异：照 m11 抄回一条 m_onHit 减速补挂（根刺不该有减速 ⇒ 必须被判红）
            string mutatedFile = RuntimeCode() + "\n        // mutated\n        proj.m_onHit += OnRootHit;\n        DdEnemyDebuffs.ApplySlow(victim, 50f, 3f);\n";

            Assert.Contains("m_onHit", mutatedFile);   // 自证变异真的发生
            Assert.False(DanglingGuardInvariant(mutatedFile, RuntimeMethodCode(UpdateSignature), RuntimeMethodCode(FireShotSignature)),
                "给根刺补回减速 onHit 必须被锁判红");
        }

        [Fact]
        public void LaunchOffset_ComesFromCoreConstant()
        {
            Assert.True(LaunchOffsetInvariant(RuntimeCode()));
        }

        [Fact]
        public void LaunchOffset_LiteralRestored_Mutation_IsCaughtByLock()
        {
            string code = RuntimeCode();
            string mutated = code.Replace("_dir * RootBarrageRules.LaunchOffsetMeters", "_dir * 0.4f");

            Assert.DoesNotContain("_dir * RootBarrageRules.LaunchOffsetMeters", mutated);   // 自证变异真的发生
            Assert.False(LaunchOffsetInvariant(mutated), "运行时写死偏移必须被锁判红");
        }

        [Fact]
        public void ShotDirection_UsesTwoAxisJitter_FromProfileConstant()
        {
            Assert.True(SpreadInvariant(RuntimeCode(), RuntimeMethodCode(ShotDirectionSignature)),
                "散布必须是「绕 up 偏航 + 绕 Cross(dir,up) 俯仰」两轴抖动，角度取档内 SpreadDegrees（禁写死角度）");
        }

        [Fact]
        public void ShotDirection_HardcodedAngle_Mutation_IsCaughtByLock()
        {
            // 变异：把档内角度换成运行时字面量 10f（两处各写一份角度 = 校准点分裂）
            string body = RuntimeMethodCode(ShotDirectionSignature);
            string mutated = body.Replace("float spread = _profile.SpreadDegrees;", "float spread = 10f;");

            Assert.DoesNotContain("_profile.SpreadDegrees", mutated);   // 自证变异真的发生
            Assert.False(SpreadInvariant(RuntimeCode(), mutated), "写死散布角必须被锁判红");
        }

        [Fact]
        public void BuildHitData_BackfillsRootProjectileFeel_IncludingZeroPushForce()
        {
            Assert.True(FeelBackfillInvariant(RuntimeCode(), RuntimeMethodCode(BuildHitDataSignature)),
                "手感回填必须读 prefab 四字段（force/blockable/dodgeable/backstab）并与 Core 取证快照比对漂移");
        }

        [Fact]
        public void BuildHitData_BeamForceForty_Mutation_IsCaughtByLock()
        {
            // 变异：把推力照 m11 光束写死成 40（根刺无推力 → 25 连发持续推怪）
            string body = RuntimeMethodCode(BuildHitDataSignature);
            string mutated = body.Replace("hit.m_pushForce = proj.m_attackForce;", "hit.m_pushForce = 40f;");

            Assert.DoesNotContain("hit.m_pushForce = proj.m_attackForce;", mutated);   // 自证变异真的发生
            Assert.False(FeelBackfillInvariant(RuntimeCode(), mutated), "写死 force 40 必须被锁判红");
        }

        [Fact]
        public void Runtime_HasNoTintPath_RootProjectileKeepsVanillaGreen()
        {
            Assert.True(NoTintInvariant(RuntimeCode()), "根刺无点光（Light=0）⇒ 运行时不得出现任何染色代码");
        }

        [Fact]
        public void Runtime_LightTintCopiedFromBeam_Mutation_IsCaughtByLock()
        {
            // 变异：照 m11 抄一段点光染色进来（根刺没有 Light 组件 = 死代码 + 违背「保真绿色」裁决）
            string mutatedFile = RuntimeCode()
                + "\n        Light[] lights = go.GetComponentsInChildren<Light>(true);\n"
                + "        light.color = new Color(1f, 0.55f, 0.2f, 1f);\n";

            Assert.Contains("GetComponentsInChildren<Light>", mutatedFile);   // 自证变异真的发生
            Assert.False(NoTintInvariant(mutatedFile), "抄回点光染色必须被锁判红");
        }

        // ============================================================================================
        // ⑪b BuildHitData 逐行等价（N-3：把注入收尾段也纳入等价锁）
        // ============================================================================================

        [Fact]
        public void BuildHitData_IsLineByLineEquivalentToVanillaBeam()
        {
            string barrageBody = RuntimeMethodCode(BuildHitDataSignature);
            string beamBody = VanillaBeamMethodCode(BuildHitDataSignature);

            Assert.True(BuildHitDataEquivalent(barrageBody, beamBody),
                "DdRootBarrage.BuildHitData 与 DdVanillaBeam.BuildHitData 必须逐行等价，"
                + "唯一允许的增行是 WarnFeelDrift(proj);（漂移诊断）");
            // 自证对照组不是空方法：m11 侧也必须含关键回填行
            Assert.Contains("hit.m_skillRaiseAmount = 0f;", beamBody);
            Assert.Contains("hit.m_pushForce = proj.m_attackForce;", beamBody);
        }

        [Fact]
        public void BuildHitData_SkillRaiseDrift_Mutation_IsCaughtByLock()
        {
            string barrageBody = RuntimeMethodCode(BuildHitDataSignature);
            string beamBody = VanillaBeamMethodCode(BuildHitDataSignature);
            string mutated = barrageBody.Replace("hit.m_skillRaiseAmount = 0f;", "hit.m_skillRaiseAmount = 1f;");

            Assert.DoesNotContain("hit.m_skillRaiseAmount = 0f;", mutated);   // 自证变异真的发生
            Assert.False(BuildHitDataEquivalent(mutated, beamBody), "单侧改涨级必须被等价锁判红");
        }

        [Fact]
        public void BuildHitData_ExtraFieldOutsideWhitelist_Mutation_IsCaughtByLock()
        {
            // 变异：在允许范围外加一行（白名单只放 WarnFeelDrift(proj)，其它增行一律红）
            string barrageBody = RuntimeMethodCode(BuildHitDataSignature);
            string beamBody = VanillaBeamMethodCode(BuildHitDataSignature);
            string mutated = barrageBody.Replace("hit.SetAttacker(_caster);",
                "hit.SetAttacker(_caster);\n            hit.m_healthReturn = 5f;");

            Assert.Contains("hit.m_healthReturn = 5f;", mutated);   // 自证变异真的发生
            Assert.False(BuildHitDataEquivalent(mutated, beamBody), "白名单外的增行必须被锁判红");
        }

        [Fact]
        public void BuildHitData_DriftCheckLineMissing_Mutation_IsCaughtByLock()
        {
            // 变异：删掉唯一的允许差异行（自证白名单检查不是「删了就等价」的空口）
            string barrageBody = RuntimeMethodCode(BuildHitDataSignature);
            string beamBody = VanillaBeamMethodCode(BuildHitDataSignature);
            string mutated = barrageBody.Replace("WarnFeelDrift(proj);", "");

            Assert.DoesNotContain("WarnFeelDrift(proj);", mutated);   // 自证变异真的发生
            Assert.False(BuildHitDataEquivalent(mutated, beamBody), "删掉允许差异行也必须判红（白名单自证）");
        }

        // ============================================================================================
        // ⑦b 缺 Projectile 组件也熔断 / ⑪c 漂移首检即止
        // ============================================================================================

        [Fact]
        public void FireShot_MissingProjectileComponent_AlsoFuses()
        {
            Assert.True(MissingProjectileFusesInvariant(RuntimeMethodCode(FireShotSignature)),
                "缺 Projectile = 载体级故障，必须与 instantiate-null / catch 一样置满发数熔断（不得逐发重试 25 次）");
        }

        [Fact]
        public void FireShot_MissingProjectileFuseRemoved_Mutation_IsCaughtByLock()
        {
            string body = RuntimeMethodCode(FireShotSignature);
            int at = body.IndexOf("WarnOnce(\"no-projectile\"", StringComparison.Ordinal);
            Assert.True(at >= 0);
            int fuseAt = body.IndexOf("_shotsFired = _profile.BurstCount;", at, StringComparison.Ordinal);
            Assert.True(fuseAt > at);   // 自证现场：熔断行确实在 no-projectile 之后
            string mutated = body.Remove(fuseAt, "_shotsFired = _profile.BurstCount;".Length);

            Assert.True(mutated.Length < body.Length);   // 自证变异真的发生
            Assert.False(MissingProjectileFusesInvariant(mutated), "删掉该路径熔断必须被锁判红");
        }

        [Fact]
        public void WarnFeelDrift_ChecksOnceOnly()
        {
            Assert.True(FeelDriftFirstCheckInvariant(RuntimeCode(), RuntimeMethodCode("private static void WarnFeelDrift(Projectile proj)")),
                "WarnFeelDrift 必须首检即止（守卫 → 置位 → 逐字段比对），避免 25 发×4 次无效字符串拼接");
        }

        [Fact]
        public void WarnFeelDrift_FirstCheckFlagRemoved_Mutation_IsCaughtByLock()
        {
            string body = RuntimeMethodCode("private static void WarnFeelDrift(Projectile proj)");
            string mutated = body.Replace("s_feelDriftChecked = true;", "");

            Assert.DoesNotContain("s_feelDriftChecked = true;", mutated);   // 自证变异真的发生
            Assert.False(FeelDriftFirstCheckInvariant(RuntimeCode(), mutated), "不置首检标记必须被锁判红");
        }

        // ============================================================================================
        // ⑬ Core 契约段落（文本存在性锁）
        // ============================================================================================

        [Fact]
        public void CoreRules_KeepRootZNetViewAndSuppressContract()
        {
            Assert.True(CoreContractInvariant(CoreRulesCode()));
        }

        [Fact]
        public void CoreRules_ContractRemoved_Mutation_IsCaughtByLock()
        {
            string code = CoreRulesCode();
            string mutated = code.Replace("根 ZNetView 绝不能剥", "根 ZNetView 可剥");

            Assert.DoesNotContain("根 ZNetView 绝不能剥", mutated);   // 自证变异真的发生
            Assert.False(CoreContractInvariant(mutated), "删掉契约段落必须被锁判红");
        }

        // ============================================================================================
        // ⑭ 数据锁：S02_volley 不得在同键上再启用空中扇形档
        // ============================================================================================

        [Fact]
        public void RootBarrage_KeyNotAlsoFan()
        {
            // 「同键两处各写」是断环重灾区：DispatchVolley 里 rootBarrage 排在 fan 之前，
            // 两边同时启用 ⇒ fan 那一条永不执行。本锁是**数据事实锁**（表是唯一真源，无变异面）。
            Assert.True(RootBarrageRules.RootBarrageProfileFor(RootBarrageRules.MechanicKey).Enabled);
            Assert.False(BossMechanicRules.VolleyFanProfileFor(RootBarrageRules.MechanicKey).Enabled,
                "S02_volley 已改原版根刺弹幕直放，不得再启用空中扇形档");
            // 同理不得落在 m11 光束档 / 落雷档上
            Assert.False(VanillaBeamRules.BeamProfileFor(RootBarrageRules.MechanicKey).Enabled);
            Assert.False(BossMechanicRules.VolleyUsesLightningStrike(RootBarrageRules.MechanicKey));
        }

        [Fact]
        public void RootBarrage_KeyNotAlsoFan_GuardIsRealByProbe()
        {
            // 自证上一条锁的判据不是摆设：换一个**确实启用**扇形档的键（S04_volley），
            // 同一判据读到 Enabled=true ⇒ 说明判据确实在读表，而不是恒假。
            string otherKey = "S04_volley";
            Assert.True(BossMechanicRules.VolleyFanProfileFor(otherKey).Enabled);
            Assert.False(RootBarrageRules.RootBarrageProfileFor(otherKey).Enabled);
        }
    }
}
