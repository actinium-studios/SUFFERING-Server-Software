using LiteNetLib;
using MoonSharp.Interpreter;
using Serilog;

namespace SUFFERING_Server_Software.Modding;

/// <summary>
/// Builds the sandboxed Lua state a mod runs in, and defines everything the mod can call.
/// If it isn't set up here, mods can't reach it.
/// </summary>
internal static class ModSandbox
{
    static ModSandbox()
    {
        // Only types registered here are visible to Lua. Never register whole assemblies.
        UserData.RegisterType<LuaPlayer>();
    }

    /// <param name="modId">Folder name of the mod, used in log lines.</param>
    /// <param name="net">The network manager, used by the game.* functions.</param>
    /// <param name="subscribe">Called when the mod runs events.on(name, fn).</param>
    public static Script Create(string modId, NetManager net, Action<string, DynValue> subscribe)
    {
        // Soft sandbox: no io, no os.execute, no load/loadfile/dofile/require, no debug.
        var script = new Script(CoreModules.Preset_SoftSandbox);

        // print() goes to the server log instead of nowhere
        script.Options.DebugPrint = msg => Log.Information("[{Mod}] {Message}", modId, msg);

        script.Globals["log"] = (Action<string>)(msg => Log.Information("[{Mod}] {Message}", modId, msg));

        // Written as an explicit callback (not a C# delegate) so MoonSharp checks the
        // arguments itself and gives a clear error if a mod calls it wrongly.
        var events = new Table(script);
        events["on"] = DynValue.NewCallback((_, args) =>
        {
            var name = args.AsType(0, "events.on", DataType.String).String;
            var fn = args.AsType(1, "events.on", DataType.Function);
            subscribe(name, fn);
            return DynValue.Nil;
        });
        script.Globals["events"] = events;

        var game = new Table(script);

        // There is no chat packet yet, so for now this only prints to the server console.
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
