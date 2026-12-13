using LiteNetLib;
using MoonSharp.Interpreter;

namespace SUFFERING_Server_Software.Modding;

[MoonSharpUserData]
public sealed class LuaPlayer
{
    private readonly NetManager _net;
    private readonly LiteNetPeer _peer;

    public LuaPlayer(NetManager net, LiteNetPeer peer)
    {
        _net = net;
        _peer = peer;
    }

#pragma warning disable IDE1006
    public int id => _peer.Id;

    public string address => _peer.Address.ToString();

    public void kick() => _net.DisconnectPeer(_peer);
#pragma warning restore IDE1006
}
