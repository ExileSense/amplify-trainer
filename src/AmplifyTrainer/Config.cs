using System.Text.Json;

namespace AmplifyTrainer;

/// <summary>Remembers the Songs folder and the last options used, next to the user's app data.</summary>
public sealed class Config
{
    public string SongsFolder { get; set; } = "";
    public double SpacingMultiplier { get; set; } = 1.5;
    public bool SpaceStreams { get; set; } = true;
    public bool RotateSliders { get; set; } = true;
    public bool AccentAngles { get; set; }
    public bool KiaiOnly { get; set; }

    public static string Directory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AmplifyTrainer");

    private static string path => Path.Combine(Directory, "config.json");

    public static Config Load()
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<Config>(File.ReadAllText(path)) ?? new Config();
        }
        catch { /* fall through to defaults */ }

        return new Config();
    }

    public void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* not worth bothering the user about */ }
    }

    /// <summary>Stable's default install path, used to pre-fill the folder on first run.</summary>
    public static string GuessSongsFolder()
    {
        string[] candidates =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "osu!", "Songs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local", "osu!", "Songs"),
            @"C:\osu!\Songs",
        };

        return candidates.FirstOrDefault(System.IO.Directory.Exists) ?? "";
    }
}
