using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // M7-05 切片十a：透明 shader 选型 resolver（Core 纯函数，离线可测，零 UnityEngine 依赖）。
    //
    // 背景（细案 v2 §1/§2）：Custom/Creature 是 opaque shader（无 _SrcBlend/_DstBlend/_ZWrite/_Mode），
    // 真透明只能换内建透明 shader。候选名在 globalgamemanagers 名表内只是「编译进包」，
    // 不等于运行时 Shader.Find 拿得到（Unity 6 会剥离未引用变体），所以端内探针 + 本 resolver 定选。
    //
    // 判定标准（细案 §2.4）：
    //   - 真透明主体：shader 名命中优先级清单 且 _SrcBlend/_DstBlend/_ZWrite/_Color 四属性齐备；
    //   - 优先级：Standard > Legacy Shaders/Transparent/Bumped Diffuse > Legacy Shaders/Transparent/Diffuse > Unlit/Transparent；
    //   - rim 候选：含 _FresnelFade / _EdgeGlow / _GlowColor 任一（细案 §1.4 真实 fresnel 属性名）；
    //   - 诚实结论：四优先名无一命中且四要件齐备 → RecommendedBodyShader=null、HasUsableTransparentShader=false。
    // 本片只选型不改渲染（10b 才把选定 shader 接进 GhostMaterial.Build），纯只读零副作用。

    /// <summary>单个 shader 的端内探针记录：shader 名 + 选型所需属性标志。由 dd_shaderprobe 探针产出，resolver 消费。</summary>
    public sealed class ShaderProbeRecord
    {
        public string Name;             // shader 名（Shader.Find 拿到的 name）
        public bool HasSrcBlend;        // _SrcBlend
        public bool HasDstBlend;        // _DstBlend
        public bool HasZWrite;          // _ZWrite
        public bool HasColor;           // _Color
        public bool HasEmissionColor;   // _EmissionColor（仅探针落盘用，不参与选型门槛）
        public bool HasFresnelFade;     // _FresnelFade（rim）
        public bool HasFresnelFadePower;// _FresnelFadePower（仅探针落盘用，不参与 rim 门槛）
        public bool HasEdgeGlow;        // _EdgeGlow（rim）
        public bool HasGlowColor;       // _GlowColor（rim）
        public bool HasGlowPower;       // _GlowPower（仅探针落盘用，不参与 rim 门槛）
    }

    /// <summary>resolver 选型结果。</summary>
    public sealed class PhantomShaderSelection
    {
        /// <summary>透明主体推荐 shader 名；null = 无可用透明 shader（诚实结论）。</summary>
        public string RecommendedBodyShader;
        /// <summary>是否选出可用透明主体 shader（RecommendedBodyShader != null 的便捷别名）。</summary>
        public bool HasUsableTransparentShader;
        /// <summary>rim 候选 shader 名单（含 _FresnelFade/_EdgeGlow/_GlowColor 任一，去重保序）。</summary>
        public List<string> RimCandidates;

        public PhantomShaderSelection()
        {
            RecommendedBodyShader = null;
            HasUsableTransparentShader = false;
            RimCandidates = new List<string>();
        }
    }

    public static class PhantomShaderResolver
    {
        /// <summary>透明主体优先级（细案 §2.4）：Standard &gt; Legacy Bumped Diffuse &gt; Legacy Diffuse &gt; Unlit/Transparent。</summary>
        public static readonly string[] BodyPriority = new string[]
        {
            "Standard",
            "Legacy Shaders/Transparent/Bumped Diffuse",
            "Legacy Shaders/Transparent/Diffuse",
            "Unlit/Transparent",
        };

        /// <summary>透明主体四要件（细案 §2.4 判定标准）：_SrcBlend/_DstBlend/_ZWrite/_Color 齐备。</summary>
        public static bool IsTransparentBodyEligible(ShaderProbeRecord r)
        {
            if (r == null || string.IsNullOrEmpty(r.Name)) return false;
            return r.HasSrcBlend && r.HasDstBlend && r.HasZWrite && r.HasColor;
        }

        /// <summary>rim 候选：含 _FresnelFade / _EdgeGlow / _GlowColor 任一（细案 §1.4）。</summary>
        public static bool IsRimCandidate(ShaderProbeRecord r)
        {
            if (r == null || string.IsNullOrEmpty(r.Name)) return false;
            return r.HasFresnelFade || r.HasEdgeGlow || r.HasGlowColor;
        }

        /// <summary>按细案 §2.4 优先级选型。records 为 null/空 或全不满足时，诚实返回「无可用透明 shader」。</summary>
        public static PhantomShaderSelection Resolve(IEnumerable<ShaderProbeRecord> records)
        {
            var selection = new PhantomShaderSelection();

            if (records == null) return selection;

            // 透明主体：按优先级顺序取第一个四要件齐备的命中。
            for (int p = 0; p < BodyPriority.Length; p++)
            {
                string wanted = BodyPriority[p];
                foreach (var r in records)
                {
                    if (r == null) continue;
                    if (!string.Equals(r.Name, wanted, StringComparison.Ordinal)) continue;
                    if (IsTransparentBodyEligible(r))
                    {
                        selection.RecommendedBodyShader = r.Name;
                        selection.HasUsableTransparentShader = true;
                        break;
                    }
                }
                if (selection.HasUsableTransparentShader) break;
            }

            // rim 候选：去重保序。
            foreach (var r in records)
            {
                if (r == null || string.IsNullOrEmpty(r.Name)) continue;
                if (!IsRimCandidate(r)) continue;
                if (selection.RimCandidates.Contains(r.Name)) continue;
                selection.RimCandidates.Add(r.Name);
            }

            return selection;
        }
    }
}
