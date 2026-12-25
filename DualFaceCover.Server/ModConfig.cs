using System.Text.Json;

namespace DualFaceCover.Server;

/// <summary>Settings from config.json next to the mod's DLL.</summary>
public sealed class ModConfig
{
    private const string FileName = "config.json";

    private const string DefaultFile =
        """
        {
          // true = wear any two face covers together, and wear face covers with any helmet, headset or eyewear (Expect a LOT of clipping issues).
          // false = the normal rules: one mask plus one balaclava or shemagh.
          // Restart the server and the game after changing this.
          "DisableAllRestrictions": false
        }

        """;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public bool DisableAllRestrictions { get; set; }

    /// <summary>Reads the file, creating it first if it is missing. Throws if it can't be read.</summary>
    public static ModConfig Load(string folder)
    {
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path))
        {
            File.WriteAllText(path, DefaultFile);
        }

        return JsonSerializer.Deserialize<ModConfig>(File.ReadAllText(path), Options) ?? new ModConfig();
    }
}
