using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 伤害数字分色 · 多人全端同步（保底版乙）——纯核心规则层：零 Unity / BepInEx / Harmony 依赖，xUnit 离线直测。
    // 依据：.scratch/mp-damage-color-coop/spec-damage-color-coop.md（r2 修订版）
    // 宿主侧（src/DamageNumberColorCoop.cs）只用这里的判据/配对队列，自己不写映射表。
    //
    // 为什么配对键是「原版发送时那一笔的 (textType, pos, text)」而不是序号：
    //   原版 RPC_DamageText 的载荷只有 (int type, Vector3 pos, string text, bool player)，没有可用的序列号；
    //   且本单口径「原版包零改动」⇒ 不能往原版包里塞号。接收端同时收到「原版文字」和「我们的色号包」两条 RPC，
    //   只能靠包体里已有的字段配对；配不上就过期丢弃（宁可不染，不可染错）。
    //
    // 为什么 pos 用浮点「精确相等」而不是容差：
    //   两端都源自 ShowText 的同一个 pos 实参（hit.m_point）。原版 ZPackage.Write(Vector3) 写 3 个 IEEE754
    //   float；ZRpc 对 Vector3 也是逐通道 Write(x/y/z)、接收端逐通道 ReadSingle（d23/ZRpc.cs:342-347 / :425-427）
    //   ⇒ 位级相同，不需要容差。唯一要归一的是 -0.0f（数值 == 但位模式与 +0.0f 不同）。
    //
    // 为什么传色号 id（1..5）而不是 RGB：
    //   配色表单一真源在 DamageNumberColorRules.Rgb；收端按 id 自己换算，以后改配色只改一处；
    //   id 可校验（越界直接丢），RGB 三元组「任意 int 都像个颜色」没法校验。
    //   0 = 物理白（不传不收：白到白没有意义）；1..5 复用既有 DamageNumberTint 枚举，不另造码表。
    // ============================================================================================

    /// <summary>
    /// 配对键：原版 <c>DamageText.ShowText(TextType, Vector3, string, bool)</c> 发出去的
    /// <c>(textType, pos, text)</c> 三元组。两端各自由同一批值构造 ⇒ 位级可比。
    /// </summary>
    public readonly struct DamageNumberTextKey : IEquatable<DamageNumberTextKey>
    {
        public readonly int TextType;
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly string Text;

        private DamageNumberTextKey(int textType, float x, float y, float z, string text)
        {
            TextType = textType;
            X = NormalizeZero(x);
            Y = NormalizeZero(y);
            Z = NormalizeZero(z);
            Text = text ?? string.Empty;
        }

        /// <summary>构造配对键：-0.0f 归一成 +0.0f；null 文本视同空串。</summary>
        public static DamageNumberTextKey Create(int textType, float x, float y, float z, string text)
        {
            return new DamageNumberTextKey(textType, x, y, z, text);
        }

        // -0.0f == 0f 为真，但两者位模式不同、GetHashCode 可能不同 ⇒ 统一归一成 +0.0f（见文件头）。
        private static float NormalizeZero(float v)
        {
            return v == 0f ? 0f : v;
        }

        public bool Equals(DamageNumberTextKey other)
        {
            return TextType == other.TextType
                && X == other.X
                && Y == other.Y
                && Z == other.Z
                && string.Equals(Text, other.Text, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is DamageNumberTextKey && Equals((DamageNumberTextKey)obj);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int h = TextType;
                h = (h * 397) ^ X.GetHashCode();
                h = (h * 397) ^ Y.GetHashCode();
                h = (h * 397) ^ Z.GetHashCode();
                h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(Text);
                return h;
            }
        }
    }

    /// <summary>
    /// 联机分色的纯判据（谁该发 / 谁该收 / 值是否可信）。对端喂来的一切数值都当不可信输入。
    /// </summary>
    public static class DamageNumberColorCoopRules
    {
        /// <summary>每方向等待队列容量上限（满则丢最旧；最多 64 条内存，永不无限增长）。</summary>
        public const int MaxPendingEntries = 64;

        /// <summary>等待表项有效期（秒）。正常同帧/邻帧就配上了；晚于 2 秒的色号包直接丢弃 ⇒ 该条保持原版白。</summary>
        public const float PendingTtlSeconds = 2f;

        /// <summary>配对键文本最大长度（对端喂超长串一律拒；先例 TrueFormAttackAnimRules.MaxAnimNameLength=64）。</summary>
        public const int MaxTextLength = 64;

        /// <summary>原版 DamageText.TextType 的最小值（Normal）。</summary>
        public const int TextTypeMin = 0;

        /// <summary>原版 DamageText.TextType 的最大值（Bonus；DamageText.cs:8-19 共 8 值）。</summary>
        public const int TextTypeMax = 7;

        /// <summary>可染色的元素色号：1..5（Fire..Spirit）。0=物理白不传不收，越界一律拒。</summary>
        public static bool IsValidTint(int tint)
        {
            return tint >= (int)DamageNumberTint.Fire && tint <= (int)DamageNumberTint.Spirit;
        }

        /// <summary>原版 TextType 合法区间 0..7。</summary>
        public static bool IsValidTextType(int textType)
        {
            return textType >= TextTypeMin && textType <= TextTypeMax;
        }

        /// <summary>配对键文本：非空且长度 ≤ 64。</summary>
        public static bool IsValidText(string text)
        {
            return !string.IsNullOrEmpty(text) && text.Length <= MaxTextLength;
        }

        /// <summary>
        /// 发送门（补丁 D 的 Prefix 用）：无本机上下文 / cfg 关 / 无就绪 peer / 色号非法（含物理白 0）/
        /// TextType 越界 / 文本非法，任一不满足都不发。单机（hasPeers=false）⇒ 一个包都不发。
        /// </summary>
        public static bool ShouldSend(bool hasContext, bool cfgEnabled, bool hasPeers, int tint, int textType, string text)
        {
            return hasContext
                && cfgEnabled
                && hasPeers
                && IsValidTint(tint)
                && IsValidTextType(textType)
                && IsValidText(text);
        }

        /// <summary>
        /// 接收门（RPC 处理器用）：自己发出的包（本机同步派发那一份）直接丢（自己那条飘字归补丁 B 管）；
        /// cfg 关 / 色号非法 / TextType 越界 / 文本非法一律丢。
        /// </summary>
        public static bool ShouldHandleRemote(bool senderIsSelf, bool cfgEnabled, int tint, int textType, string text)
        {
            return !senderIsSelf
                && cfgEnabled
                && IsValidTint(tint)
                && IsValidTextType(textType)
                && IsValidText(text);
        }
    }

    /// <summary>
    /// 通用「配对等待队列」：FIFO、带有效期、带容量上限。
    /// 两条方向各一份（色号先到等文字 / 文字先到等色号），顺序无关；配不上就等，超过 TTL 就丢。
    /// 只在主线程被访问（无锁、零异步，与仓库「零异步」约定一致）。
    /// </summary>
    public sealed class DamageNumberPairQueue<TPayload>
    {
        private struct Entry
        {
            public DamageNumberTextKey Key;
            public TPayload Payload;
            public float AddedAt;
        }

        private readonly List<Entry> _entries = new List<Entry>();
        private readonly int _capacity;
        private readonly float _ttlSeconds;

        public DamageNumberPairQueue(int capacity, float ttlSeconds)
        {
            _capacity = capacity < 1 ? 1 : capacity;
            _ttlSeconds = ttlSeconds < 0f ? 0f : ttlSeconds;
        }

        public int Count
        {
            get { return _entries.Count; }
        }

        /// <summary>入队（先清过期；满则丢最旧一条）。</summary>
        public void Add(DamageNumberTextKey key, TPayload payload, float now)
        {
            Prune(now);
            while (_entries.Count >= _capacity)
            {
                _entries.RemoveAt(0); // 满则丢最旧
            }
            _entries.Add(new Entry { Key = key, Payload = payload, AddedAt = now });
        }

        /// <summary>按键取最早入队的一条（FIFO，取走即移除，一条只配一次）；先清过期。</summary>
        public bool TryTake(DamageNumberTextKey key, float now, out TPayload payload)
        {
            Prune(now);
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Key.Equals(key))
                {
                    payload = _entries[i].Payload;
                    _entries.RemoveAt(i);
                    return true;
                }
            }
            payload = default(TPayload);
            return false;
        }

        /// <summary>清掉 now - addedAt &gt; ttl 的过期项。</summary>
        public void Prune(float now)
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (now - _entries[i].AddedAt > _ttlSeconds)
                {
                    _entries.RemoveAt(i);
                }
            }
        }

        /// <summary>退世界/换世界整清。</summary>
        public void Clear()
        {
            _entries.Clear();
        }
    }
}
