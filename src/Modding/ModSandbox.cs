using LiteNetLib;
using MoonSharp.Interpreter;
using Serilog;

namespace SUFFERING_Server_Software.Modding;

internal static class ModSandbox
{
    static ModSandbox()
    {
        UserData.RegisterType<LuaPlayer>();
    }

    public static Script Create(string modId, NetManager net, Action<string, DynValue> subscribe)
    {
        var script = new Script(CoreModules.Preset_SoftSandbox);

        script.Options.DebugPrint = msg => Log.Information("[{Mod}] {Message}", modId, msg);

        script.Globals["log"] = (Action<string>)(msg => Log.Information("[{Mod}] {Message}", modId, msg));

        var events = new Table(script);
        events["on"] = (Action<string, DynValue>)((name, fn) =>
        {
            if (fn.Type != DataType.Function)
                throw new ScriptRuntimeException("events.on: the second argument must be a function");

            subscribe(name, fn);
        });
        script.Globals["events"] = events;

        var game = new Table(script);

        game["broadcast"] = (Action<string>)(msg => Log.Information("[{Mod}] [chat] {Message}", modId, msg));

        game["player_count"] = (Func<int>)(() => net.ConnectedPeersCount);

        game["get_player"] = (Func<int, LuaPlayer?>)(playerId =>
            net.GetPeerById(playerId) is { } peer ? new LuaPlayer(net, peer) : null);

        game["players"] = (Func<Table>)(() =>
        {
            var t = new Table(script);
            foreach (var peer in net)
                t.Append(DynValue.FromObject(script, new LuaPlayer(net, peer)));
            return t;
        });

        script.Globals["game"] = game;

        return script;
    }
}
