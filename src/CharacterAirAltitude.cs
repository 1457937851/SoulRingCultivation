using System;
using System.Reflection;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 共享反射：原版 Character.m_maxAirAltitude（摔伤基准高度）——**单一反射缓存、单一写入语义**。
    //
    // 为什么单独立一个文件（m8-s07-meteor 片 2.1 / 红队 S1）：
    //   原版摔伤结算 = Clamp01((m_maxAirAltitude - 落地 y - 4) / 16) * 100，`m_maxAirAltitude` 是基准。
    //   任何「让玩家换个高度出现」的位移都必须把基准一起搬过去，否则人一到低处就按**旧高度**结算——
    //   地图选点下坡传送（500m 量级落差）当场 100 点满摔伤，而 S07 的同波次片 1 已把滑翔摔伤减免整条移除。
    //   原版 `Player.UpdateTeleport`（反编译 `Player.cs:5972`）落地后第一件事就是
    //   `m_maxAirAltitude = base.transform.position.y` —— 本类就是这条语义的共享实现。
    //
    // 两个调用方（都必须走本类，禁各自再反射一遍同一个字段）：
    //   ① 真身飞行（`TrueBodyFlight` 的降落缓冲每 tick 钉到当前 y，落地零摔伤）；
    //   ② 传送链（`TraversalRuntime.ExecuteDashMove` 在 MoveCharacterSafely 之后钉一次）。
    //
    // 反射缺失的降级口径：**静默不动**（本类只打一条去重 Warning 由调用方自己决定要不要拒）；飞行侧另有
    // `CanGuaranteeSafeExit()` 负责「没反射就不许起飞」，传送侧则退化为「原版摔伤照常结算」——不谎报成功。
    // ============================================================================================

    /// <summary>原版 <c>Character.m_maxAirAltitude</c> 的共享读写口（反射缓存懒加载一次，命中后零开销）。</summary>
    internal static class CharacterAirAltitude
    {
        /// <summary>反射字段（private；原版 `Character.cs:340` 同级字段族）。供飞行侧的「能不能安全退出」判据读。</summary>
        internal static readonly FieldInfo Field = typeof(Character).GetField(
            "m_maxAirAltitude", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        /// <summary>反射是否可用（缺字段 = 飞行侧拒结起飞、传送侧退化原版结算）。</summary>
        internal static bool IsAvailable { get { return Field != null; } }

        /// <summary>读当前基准（缺字段返回 NaN，与飞行侧旧口径一致）。</summary>
        internal static float Read(Character character)
        {
            if (character == null || Field == null) return float.NaN;
            object raw = Field.GetValue(character);
            return raw is float ? (float)raw : float.NaN;
        }

        /// <summary>
        /// 把基准钉到角色**当前** y：落地时基准 − y ≈ 0 ⇒ 零摔伤。
        /// 传送到低处后必须调（否则按旧高度结算）；飞行降落期每 tick 调（理由见文件头）。
        /// 任何异常只打 Warning 不抛：一条观感/伤害缺陷不能把施放链打断。
        /// </summary>
        internal static void PinToCurrentHeight(Character character)
        {
            if (character == null || Field == null) return;
            try
            {
                Field.SetValue(character, character.transform.position.y);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[AirAltitude] pin m_maxAirAltitude failed: " + e.Message);
                }
            }
        }
    }
}
