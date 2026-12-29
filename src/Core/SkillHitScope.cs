using System;
using System.Threading;

namespace DouluoDalu
{
    // 技能主动伤害作用域：显式区分 Mod 技能主动命中与应抑制的平砍（线程/重入安全）
    public static class SkillHitScope
    {
        private static readonly AsyncLocal<int> s_depth = new AsyncLocal<int>();

        // 平砍伤害压制窗口（Time.time 口径的结束时刻，工单 12 自 SkillCustom 迁入）：
        // 剑气斩等主动技能释放期间压制原版武器平砍伤害，配合 Enter() 显式放行 Mod 主动技能伤害。
        // 多来源（Payload 计划 / 引导组件）叠加时只取更晚的结束时刻（ExtendSuppressWindow 取 max）。
        public static float SuppressVanillaDamageUntil;

        /// <summary>取 max 延长压制窗口：结束时刻只进不退，多个技能同时要求压制时以最晚者为准。</summary>
        public static void ExtendSuppressWindow(float until)
        {
            if (until > SuppressVanillaDamageUntil) SuppressVanillaDamageUntil = until;
        }

        /// <summary>退出世界等场景复位压制窗口（清空残留的未到期压制）。</summary>
        public static void ResetSuppressWindow()
        {
            SuppressVanillaDamageUntil = 0f;
        }

        public static bool IsActive => s_depth.Value > 0;

        public static int Depth => s_depth.Value;

        public static ScopeToken Enter()
        {
            int prev = s_depth.Value;
            s_depth.Value = prev + 1;
            return new ScopeToken(prev);
        }

        public struct ScopeToken : IDisposable
        {
            private readonly int _prev;
            private bool _disposed;

            internal ScopeToken(int prev)
            {
                _prev = prev;
                _disposed = false;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                s_depth.Value = _prev;
            }
        }
    }
}
