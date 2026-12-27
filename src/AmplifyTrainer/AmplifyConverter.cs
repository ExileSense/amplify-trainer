using System.Text;
using AmplifyTrainer.Amplify;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.Formats;
using osu.Game.IO;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Osu;
using osu.Game.Skinning;

namespace AmplifyTrainer;

public sealed record AmplifyOptions
{
    public double SpacingMultiplier { get; init; } = 1.5;
    public bool SpaceStreams { get; init; } = true;
    public bool RotateSliders { get; init; } = true;
    public bool AccentAngles { get; init; }
    public bool KiaiOnly { get; init; }
}

public static class AmplifyConverter
{
    /// <summary>Marks generated maps so they can be found and cleaned up. Search this in song select.</summary>
    public const string TAG = "amplifytrainer";

    /// <summary>
    /// osu!stable runs on .NET Framework, where a path of 260 characters or more throws
    /// PathTooLongException. Its Songs folder watcher calls Path.GetDirectoryName on every new
    /// file, so writing a longer path does not merely fail to load: it crashes the game. .NET 10
    /// here has no such limit and will happily write one, so the cap has to be enforced by us.
    /// 255 leaves a little room below stable's 259.
    /// </summary>
    public const int MAX_PATH_LENGTH = 255;

    /// <summary>
    /// Reads a stable .osu, applies the Amplify mod exactly as the lazer ruleset does, and writes the
    /// result back into the same folder as a new difficulty. The audio is untouched, so nothing is copied.
    /// </summary>
    /// <returns>The full path of the file written.</returns>
    public static string Generate(string sourceOsuPath, AmplifyOptions options, bool overwrite = true)
    {
        string folder = Path.GetDirectoryName(sourceOsuPath)
                        ?? throw new InvalidOperationException("The .osu file has no containing folder.");

        // FIRST_LAZER_VERSION stops the decoder flooring coordinates with (int) casts; StableCompat
        // rounds them properly on the way back out.
        Beatmap content;
        using (var stream = File.OpenRead(sourceOsuPath))
        using (var reader = new LineBufferedReader(stream))
            content = new LegacyBeatmapDecoder(LegacyBeatmapEncoder.FIRST_LAZER_VERSION).Decode(reader);

        // Read the mode from the file rather than from the decoded beatmap: LegacyBeatmapDecoder
        // resolves "Mode:" through a RulesetStore that is not populated here, and swallows the
        // failure, leaving every beatmap looking like osu!standard. A mania map would convert
        // silently without this.
        int mode = ReadMode(sourceOsuPath);

        if (mode != 0)
            throw new NotSupportedException($"Only osu!standard difficulties can be amplified; this one is {ModeName(mode)}.");

        if (content.HitObjects.Count == 0)
            throw new NotSupportedException("That difficulty has no hit objects.");

        // Decode the storyboard from the same file so background video and inline events survive.
        osu.Game.Storyboards.Storyboard storyboard;
        using (var stream = File.OpenRead(sourceOsuPath))
        using (var reader = new LineBufferedReader(stream))
            storyboard = new LegacyStoryboardDecoder().Decode(reader);

        storyboard.Beatmap = content;

        LegacySkin skin;
        using (var stream = File.OpenRead(sourceOsuPath))
        using (var reader = new LineBufferedReader(stream))
            skin = new LegacySkin(new SkinInfo(), null!) { Configuration = new LegacySkinDecoder().Decode(reader) };

        var mod = new OsuModAmplify
        {
            SpacingMultiplier = { Value = options.SpacingMultiplier },
            SpaceStreams = { Value = options.SpaceStreams },
            RotateSliders = { Value = options.RotateSliders },
            AccentAngles = { Value = options.AccentAngles },
            KiaiOnly = { Value = options.KiaiOnly },
        };

        // Running the mod through GetPlayableBeatmap is what keeps this identical to in-game: lazer
        // applies IApplicableToBeatmap mods after ApplyDefaults and after the beatmap processor's
        // PostProcess, so object scale and stacking are already resolved when the solver runs.
        var working = new FlatWorkingBeatmap(content);
        var playable = working.GetPlayableBeatmap(new OsuRuleset().RulesetInfo, new Mod[] { mod });

        StableCompat.Mutate(playable);

        string difficultyName = DifficultyNameFor(content.BeatmapInfo.DifficultyName, options);

        playable.BeatmapInfo.DifficultyName = difficultyName;

        // Unsubmitted: without these the file would still claim to be the ranked map it came from.
        playable.BeatmapInfo.OnlineID = -1;
        playable.BeatmapInfo.BeatmapSet = null;

        var metadata = playable.BeatmapInfo.Metadata;
        if (!metadata.Tags.Contains(TAG, StringComparison.OrdinalIgnoreCase))
            metadata.Tags = string.IsNullOrWhiteSpace(metadata.Tags) ? TAG : $"{metadata.Tags} {TAG}";

        string destination = Path.Combine(folder, FileNameFor(metadata, difficultyName, folder));

        if (!overwrite && File.Exists(destination))
            throw new IOException($"{Path.GetFileName(destination)} already exists.");

        // Write to a temp file first so a failure can't leave a half-written .osu in the Songs folder.
        // LegacyStoryboardEncoder writes the background line from storyboard.BeatmapInfo, not from
        // the beatmap it is handed. Without this the generated map loses its background image.
        storyboard.BeatmapInfo = playable.BeatmapInfo;

        string temp = destination + ".tmp";

        using (var stream = File.Create(temp))
        using (var writer = new StreamWriter(stream, Encoding.UTF8))
        {
            writer.NewLine = "\r\n";
            new LegacyBeatmapEncoder(playable, skin, storyboard).Encode(writer);
        }

        File.Move(temp, destination, true);
        return destination;
    }

    /// <summary>Reads the "Mode:" field straight out of the file header.</summary>
    public static int ReadMode(string osuPath)
    {
        foreach (string line in File.ReadLines(osuPath))
        {
            if (line.StartsWith("[Metadata]", StringComparison.Ordinal) || line.StartsWith("[HitObjects]", StringComparison.Ordinal))
                break;

            if (!line.StartsWith("Mode", StringComparison.Ordinal)) continue;

            int colon = line.IndexOf(':');

            if (colon > 0 && int.TryParse(line[(colon + 1)..].Trim(), out int value))
                return value;
        }

        return 0;
    }

    private static string ModeName(int mode) => mode switch
    {
        1 => "osu!taiko",
        2 => "osu!catch",
        3 => "osu!mania",
        _ => $"mode {mode}",
    };

    public static string DifficultyNameFor(string original, AmplifyOptions options)
    {
        string suffix = $"Amplify {options.SpacingMultiplier:0.##}x";

        if (options.KiaiOnly)
            suffix += " kiai";

        return $"{original} ({suffix})";
    }

    /// <summary>
    /// Matches stable's naming so the file sits alongside the originals, shortened if the full
    /// path would reach <see cref="MAX_PATH_LENGTH"/>. The Amplify marker and the .osu extension
    /// always survive; a short hash keeps two shortened names from colliding.
    /// </summary>
    public static string FileNameFor(IBeatmapMetadataInfo metadata, string difficultyName, string folder)
    {
        static string clean(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                s = s.Replace(c, '_');

            return s;
        }

        // Split the marker off so it can be preserved while the rest is trimmed.
        int markerAt = difficultyName.LastIndexOf(" (Amplify", StringComparison.Ordinal);
        string baseDifficulty = clean(markerAt > 0 ? difficultyName[..markerAt] : difficultyName);
        string marker = clean(markerAt > 0 ? difficultyName[markerAt..] : string.Empty);

        string stem = clean($"{metadata.Artist} - {metadata.Title} ({metadata.Author.Username}) [{baseDifficulty}");
        string tail = $"{marker}].osu";

        int budget = MAX_PATH_LENGTH - folder.Length - 1;

        if (budget >= stem.Length + tail.Length)
            return stem + tail;

        string suffix = "~" + shortHash(stem + tail);
        int allowed = budget - tail.Length - suffix.Length;

        if (allowed < 10)
        {
            throw new PathTooLongException(
                $"This song's folder path is {folder.Length} characters, which leaves no room for a " +
                $"generated difficulty inside Windows' {MAX_PATH_LENGTH + 5}-character limit. "
                + "Moving your Songs folder somewhere shorter would fix it.");
        }

        return stem[..allowed].TrimEnd() + suffix + tail;
    }

    private static string shortHash(string value)
    {
        byte[] bytes = System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes)[..6].ToLowerInvariant();
    }
}
