using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace SUFFERING_Server_Software.Modding;

public enum ModType
{
    Both,
    Client,
    Server,
}

// The contents of mods/&lt;name&gt;/manifest.yaml:
// name: My Mod
// authors:
//   - Someone
// description: What it does
// game_version: "0.0.0.1"
// type: server        # both, client or server
public sealed class ModManifest
{
    public const string FileName = "manifest.yaml";

    public string Name { get; set; } = "";
    public List<string> Authors { get; set; } = [];
    public string Description { get; set; } = "";
    public string GameVersion { get; set; } = "";
    public string Type { get; set; } = "";

    [YamlIgnore]
    public ModType Side { get; private set; }

    [YamlIgnore]
    public bool RunsOnServer => Side != ModType.Client;

    public static ModManifest Load(string path)
    {
        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .Build();

        ModManifest? manifest;
        try
        {
            manifest = deserializer.Deserialize<ModManifest?>(File.ReadAllText(path));
        }
        catch (YamlException ex)
        {
            throw new InvalidOperationException(
                $"{path} (line {ex.Start.Line}): {ex.InnerException?.Message ?? ex.Message}", ex);
        }

        if (manifest is null)
            throw new InvalidOperationException($"{path}: the file is empty");

        manifest.Validate(path);
        return manifest;
    }

    private void Validate(string path)
    {
        if (string.IsNullOrWhiteSpace(Name))
            throw new InvalidOperationException($"{path}: 'name' is required");

        Side = Type.Trim().ToLowerInvariant() switch
        {
            "both" => ModType.Both,
            "client" => ModType.Client,
            "server" => ModType.Server,
            "" => throw new InvalidOperationException($"{path}: 'type' is required (both, client or server)"),
            _ => throw new InvalidOperationException($"{path}: 'type' must be both, client or server (got '{Type}')"),
        };
    }
}
