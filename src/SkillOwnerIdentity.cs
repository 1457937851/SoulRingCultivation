using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// D26（2026-12-17）：本机角色身份读取助手（<c>owner_id</c> 唯一本机来源）。
    /// <para>取值：先 <c>Player.m_localPlayer.GetPlayerID()</c>（玩家 ZDO 的 playerID 键），为 0 再用
    /// <c>Game.instance.GetPlayerProfile().GetPlayerID()</c> 兜底（角色档里的 m_playerID；<c>PlayerProfile</c>
    /// 构造时 <c>Utils.GenerateUID()</c> 生成、随角色档保存，改名/重名/跨世界都不变）。</para>
    /// <para>两者都是 0 / 取不到 ⇒ 返回空串（调用方 fail-closed：不自动授予别人的带 owner 技能；新建写入拒收）。</para>
    /// <para>零 try/catch（Gate b catch 棘轮）：只做空引用判断。</para>
    /// </summary>
    public static class SkillOwnerIdentity
    {
        /// <summary>本机角色 ID 十进制串；取不到返回空串。</summary>
        public static string LocalOwnerId()
        {
            long id = 0L;
            var local = Player.m_localPlayer;
            if (local != null) id = local.GetPlayerID();
            if (id == 0L)
            {
                var game = Game.instance;
                if (game != null)
                {
                    var profile = game.GetPlayerProfile();
                    if (profile != null) id = profile.GetPlayerID();
                }
            }
            if (id == 0L) return "";
            return id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 服务器侧：解析投稿 peer 的角色 ID（十进制串）。顺序：
        /// ① <c>peer.m_playerID</c>；② <c>peer.m_characterID</c> 对应角色 ZDO 的 <c>playerID</c> 键
        /// （<c>Player.SetPlayerID</c> 写入、与 <c>Player.GetPlayerID()</c> 同一个数）。
        /// 两者都为 0 ⇒ 返回空串（调用方必须拒绝投稿，不得盖空 owner 变全服共享）。零 catch。
        /// </summary>
        public static string PeerOwnerId(ZNetPeer peer)
        {
            if (peer == null) return "";
            long id = peer.m_playerID;
            if (id == 0L && ZDOMan.instance != null)
            {
                var zdo = ZDOMan.instance.GetZDO(peer.m_characterID);
                if (zdo != null) id = zdo.GetLong("playerID", 0L);
            }
            if (id == 0L) return "";
            return id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
