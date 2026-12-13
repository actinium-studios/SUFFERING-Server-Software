using LiteNetLib;
using MoonSharp.Interpreter;
using Serilog;
using SUFFERING;

namespace SUFFERING_Server_Software.Modding;

/// <summary>
/// Loads Lua mods from the mods/ folder and feeds them server events.
/// Each mod gets its own sandboxed Lua state (see <see cref="ModSandbox"/>).
/// When enable_mods is false in config.yaml this class does nothing.
/// Everything here runs on the server tick thread (Lua states are not thread-safe).
/// </summary>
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

        // C# events are additive, so this runs alongside the existing handlers in Program.cs
        listener.PeerConnectedEvent += p => Fire("player_join", new LuaPlayer(net, p));
        listener.PeerDisconnectedEvent += (p, info) =>
            Fire("player_leave", new LuaPlayer(net, p), info.Reason.ToString());
    }

    /// <summary>Call once after the server is listening. Loads the mods and fires server_start.</summary>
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

    /// <summary>Call once per server tick.</summary>
    public void Tick() => Fire("tick");

    /// <summary>Call when the server is shutting down.</summary>
    public void Stop() => Fire("server_stop");

    /// <summary>Calls every handler registered for <paramref name="eventName"/>.</summary>
    public void Fire(string eventName, params object[] args)
    {
        if (!_handlers.TryGetValue(eventName, out var list)) return;

        // Copy, in case a handler registers more handlers while we iterate
        foreach (var handler in list.ToArray())
        {
            try
            {
                handler.Fn.Function.Call(args);
            }
            catch (InterpreterException ex)
            {
                // One bad mod must never take the server down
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

        // Read the code and check it BEFORE anything runs. A mod that fails here never executes a line.
        var source = File.ReadAllText(entry);
        var violations = ModScanner.Scan(source);
        if (violations.Count > 0)
        {
            Log.Error("Mod: {Id} tried to run code that is not allowed to run", id);
            foreach (var v in violations.Take(5))
                Log.Warning("  main.lua line {Line}: '{Name}' is not available to mods", v.Line, v.Name);
            if (violations.Count > 5)
                Log.Warning("  ...and {More} more", violations.Count - 5);
            return;
        }

        var script = ModSandbox.Create(id, _net, (eventName, fn) => Subscribe(id, eventName, fn));
        try
        {
            script.DoString(source, null, $"{id}/main.lua");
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
