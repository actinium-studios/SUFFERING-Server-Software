using LiteNetLib;
using MoonSharp.Interpreter;
using Serilog;
using SUFFERING;

namespace SUFFERING_Server_Software.Modding;

public sealed class ModLoader
{
    private const string ModsDir = "mods";

    private sealed record Handler(string ModId, DynValue Fn);

    private readonly bool _enabled;
    private readonly bool _firstLaunch;
    private readonly NetManager _net;
    private readonly Dictionary<string, List<Handler>> _handlers = new();
    private int _loadedCount;

    public ModLoader(ServerConfig config, NetManager net, EventBasedNetListener listener)
    {
        _enabled = config.EnableMods;
        _firstLaunch = config.IsFirstLaunch;
        _net = net;

        if (!_enabled) return;

        listener.PeerConnectedEvent += p => Fire("player_join", new LuaPlayer(net, p));
        listener.PeerDisconnectedEvent += (p, info) =>
            Fire("player_leave", new LuaPlayer(net, p), info.Reason.ToString());
    }

    public void Start()
    {
        if (!_enabled)
        {
            LogDisabledNotice();
            return;
        }

        Directory.CreateDirectory(ModsDir);

        foreach (var dir in Directory.GetDirectories(ModsDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            LoadMod(dir);

        Log.Information("Loaded {Count} mod(s)", _loadedCount);
        Fire("server_start");
    }

    public void Tick() => Fire("tick");

    public void Stop() => Fire("server_stop");

    public void Fire(string eventName, params object[] args)
    {
        if (!_handlers.TryGetValue(eventName, out var list)) return;

        foreach (var handler in list.ToArray())
        {
            try
            {
                handler.Fn.Function.Call(args);
            }
            catch (InterpreterException ex)
            {
                Log.Error("[{Mod}] error in '{Event}': {Message}", handler.ModId, eventName, ex.DecoratedMessage);
            }
        }
    }

    private void LoadMod(string dir)
    {
        var id = Path.GetFileName(dir);

        var manifestPath = Path.Combine(dir, ModManifest.FileName);
        if (!File.Exists(manifestPath))
        {
            Log.Warning("Skipping mods/{Id}: no {File}", id, ModManifest.FileName);
            return;
        }

        ModManifest manifest;
        try
        {
            manifest = ModManifest.Load(manifestPath);
        }
        catch (InvalidOperationException ex)
        {
            Log.Error("Skipping mods/{Id}: {Message}", id, ex.Message);
            return;
        }

        if (!manifest.RunsOnServer)
        {
            Log.Information("Skipping {Name}: it is a client-only mod", manifest.Name);
            return;
        }

        if (manifest.GameVersion.Length > 0 && manifest.GameVersion != Protocol.GameVersion)
            Log.Warning("{Name} was made for game version {ModVersion}, but this server is {ServerVersion}. It may not work correctly.",
                manifest.Name, manifest.GameVersion, Protocol.GameVersion);

        var entry = Path.Combine(dir, "main.lua");
        if (!File.Exists(entry))
        {
            Log.Warning("Skipping {Name}: no main.lua", manifest.Name);
            return;
        }

        var script = ModSandbox.Create(id, _net, (eventName, fn) => Subscribe(id, eventName, fn));
        try
        {
            script.DoString(File.ReadAllText(entry), null, $"{id}/main.lua");
            _loadedCount++;

            var authors = manifest.Authors.Count > 0 ? $" by {string.Join(", ", manifest.Authors)}" : "";
            Log.Information("Loaded mod {Name}{Authors}", manifest.Name, authors);
        }
        catch (InterpreterException ex)
        {
            Log.Error("Mod {Name} failed to load: {Message}", manifest.Name, ex.DecoratedMessage);
            foreach (var list in _handlers.Values)
                list.RemoveAll(h => h.ModId == id);
        }
    }

    private void Subscribe(string modId, string eventName, DynValue fn)
    {
        if (!_handlers.TryGetValue(eventName, out var list))
            _handlers[eventName] = list = [];
        list.Add(new Handler(modId, fn));
    }

    private void LogDisabledNotice()
    {
        if (_firstLaunch)
        {
            Log.Warning("First launch: mods are DISABLED by default. To enable Lua mods, open config.yaml, set enable_mods to true, and restart the server.");
            Log.Information("First launch: This is your first launch of this server. For more help, visit our documentation at https://docs.actinium.top/SUFFERING-Server-Software/gettingStarted.html");
        }        else if (Directory.Exists(ModsDir) && Directory.EnumerateDirectories(ModsDir).Any())
            Log.Warning("Mods are disabled, so the folders in mods/ were not loaded. Set enable_mods to true in config.yaml to use them.");
    }
}
