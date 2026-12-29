using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    public sealed class PlayerVisualState
    {
        public float HealthRatio = 1f;
        public bool SoulActive;
        public string SoulId = "";
        public int MorphMode; // 0=无, 1=局部兽化, 2=武魂真身
        public int[] RingYears = Array.Empty<int>();
        // 量化体型缩放字节（0=缺省哨兵，回落 BeastScaleRules 合成口径）与 24-bit RGB 染色包（0=缺省，回落 TintFor）
        public int ScaleByte;
        public int TintPacked;
        // M7-05 齿轮：虚影唤出声音/亮相摆动作的选择索引字节（0=自动哨兵，见 PhantomChoiceCodec）
        public int SndByte;
        public int PoseByte;
        // A01（联机飞行镜像）：dd_vis_fly 解出的「远端是否处于真身飞行」；旧报文无该键时缺省 false。
        public bool Flying;

        public PlayerVisualState()
        {
        }

        // 5 参兼容构造：ScaleByte/TintPacked 缺省 0，不破坏既有单测与调用点
        public PlayerVisualState(float healthRatio, bool soulActive, string soulId, int morphMode, int[] ringYears)
            : this(healthRatio, soulActive, soulId, morphMode, ringYears, 0, 0)
        {
        }

        public PlayerVisualState(float healthRatio, bool soulActive, string soulId, int morphMode, int[] ringYears, int scaleByte, int tintPacked)
        {
            HealthRatio = healthRatio;
            SoulActive = soulActive;
            SoulId = soulId ?? "";
            MorphMode = morphMode;
            RingYears = ringYears ?? Array.Empty<int>();
            ScaleByte = scaleByte;
            TintPacked = tintPacked;
        }
    }

    // 玩家 ZDO 轻量视觉镜像编解码（血条比例 / 开武魂标志 / 已吸魂环年份 / 兽化与真身状态位）
    public static class PlayerVisualZdoCodec
    {
        public const string KeyHealthRatio = "dd_vis_hp";
        public const string KeySoulActive = "dd_vis_on";
        public const string KeySoulId = "dd_vis_sid";
        public const string KeyMorphMode = "dd_vis_morph";
        public const string KeyRingYears = "dd_vis_rings";
        public const string KeyScale = "dd_vis_scale";
        public const string KeyTint = "dd_vis_tint";
        public const string KeySnd = "dd_vis_snd";
        public const string KeyPose = "dd_vis_pose";
        // A01（联机飞行镜像）：真身飞行状态位（bool，第 10 个镜像键，追加末尾）。
        // 远端玩家 Character.m_flying 在客机恒 false（TrueBodyFlight 的 Harmony 前缀只对本地玩家生效），
        // 故由既有 4Hz 视觉镜像带过去；与既有 dd_vis_on 同用 ZDO Bool，缺键时 GetBool 回落 false，旧 9 键报文天然兼容。
        public const string KeyFlying = "dd_vis_fly";
        // 不再预留 dd_vis_kit：进房握手强制双端 wuhun.csv 指纹一致，kit 由 SoulId 经
        // FormKitCatalog 本地查表确定，无需额外 ZDO 键（新增键只会徒增同步面与漂移风险）。

        public static float ResolveRemoteHealthRatio(bool isDead, float zdoHealthRatio, bool hasSyncedRatio, float vanillaRatio)
        {
            if (isDead) return 0f;
            if (hasSyncedRatio && !float.IsNaN(zdoHealthRatio) && !float.IsInfinity(zdoHealthRatio) && zdoHealthRatio >= 0f)
            {
                return Math.Clamp(zdoHealthRatio, 0f, 1f);
            }
            if (float.IsNaN(vanillaRatio) || float.IsInfinity(vanillaRatio)) return 1f;
            return Math.Clamp(vanillaRatio, 0f, 1f);
        }

        public static string FormatRingYears(IEnumerable<AbsorbedRingRecord> rings)
        {
            if (rings == null) return "";
            var parts = new List<string>();
            foreach (var r in rings)
            {
                if (r != null && r.Year > 0) parts.Add(r.Year.ToString(CultureInfo.InvariantCulture));
            }
            return string.Join(",", parts);
        }

        public static int[] ParseRingYears(string csv)
        {
            if (string.IsNullOrWhiteSpace(csv)) return Array.Empty<int>();
            var segs = csv.Split(',');
            var list = new List<int>(segs.Length);
            for (int i = 0; i < segs.Length; i++)
            {
                int y;
                if (int.TryParse(segs[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out y) && y > 0)
                {
                    list.Add(y);
                }
            }
            return list.ToArray();
        }

        // 单真源委托：量化公式只存在于 BeastScaleRules.QuantizeScale/DequantizeScale，
        // 此处仅为 ZDO 读写调用方提供就近入口，绝不重复实现公式。
        // 染色打包无就近入口：唯一真源是 BeastTint.ToColor24/FromColor24（工单 02 切片 C2 已删除
        // 死转发 PackTint/UnpackTint，调用方直接走 BeastFormRules.TintFor(soulId).ToColor24()）。
        public static int QuantizeScale(float scale)
        {
            return BeastScaleRules.QuantizeScale(scale);
        }

        public static float DequantizeScale(int q)
        {
            return BeastScaleRules.DequantizeScale(q);
        }

        // A01（联机飞行镜像）：dd_vis_fly 状态位编解码（单真源）。
        // 写侧只在真身态（MorphMode>=2）把 m_flying 落成 true：普通形态/附体一律 false，防非真身被带出飞行动画；
        // 读侧只认真身态；旧 9 键报文缺键时调用方 zdo.GetBool(..., false) 得 false ⇒ DecodeFlying 恒 false（不抛不崩）。
        public static bool EncodeFlying(bool isFlying, int morphMode)
        {
            return isFlying && morphMode >= 2;
        }

        public static bool DecodeFlying(bool storedFlying, int morphMode)
        {
            return storedFlying && morphMode >= 2;
        }
    }
}
