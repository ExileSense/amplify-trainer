using System.Text.Json;

namespace AmplifyTrainer;

public sealed record BeatmapEntry(string Path, string Artist, string Title, string Creator, string Version, long Stamp)
{
    public string Display => $"{Artist} - {Title} [{Version}]";
    public string Haystack { get; } = $"{Artist} {Title} {Creator} {Version}".ToLowerInvariant();
}

/// <summary>
/// Indexes the .osu files under a stable Songs folder. Only the header of each file is read, and
/// results are cached by path and write time so a rescan of a large library is near-instant.
/// </summary>
public sealed class BeatmapLibrary
{
    private readonly List<BeatmapEntry> entries = new();

    public IReadOnlyList<BeatmapEntry> Entries => entries;

    public static string CachePath => System.IO.Path.Combine(Config.Directory, "library.json");

    public void Scan(string songsFolder, IProgress<string>? progress, CancellationToken token)
    {
        var cached = loadCache().ToDictionary(e => e.Path, StringComparer.OrdinalIgnoreCase);
        var found = new List<BeatmapEntry>();

        string[] files;

        try
        {
            files = Directory.GetFiles(songsFolder, "*.osu", SearchOption.AllDirectories);
        }
        catch (Exception e)
        {
            progress?.Report($"Could not read that folder: {e.Message}");
            return;
        }

        int done = 0;

        foreach (string file in files)
        {
            token.ThrowIfCancellationRequested();

            if (++done % 500 == 0)
                progress?.Report($"Scanning… {done:N0} of {files.Length:N0}");

            long stamp;

            try { stamp = File.GetLastWriteTimeUtc(file).Ticks; }
            catch { continue; }

            if (cached.TryGetValue(file, out var hit) && hit.Stamp == stamp)
            {
                if (hit.Version.Length > 0) found.Add(hit);
                continue;
            }

            var parsed = readHeader(file, stamp);

            if (parsed != null)
                found.Add(parsed);
        }

        entries.Clear();
        // Generated maps are excluded so an amplified map can't be amplified again by accident.
        entries.AddRange(found.OrderBy(e => e.Artist, StringComparer.OrdinalIgnoreCase)
                              .ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
                              .ThenBy(e => e.Version, StringComparer.OrdinalIgnoreCase));

        saveCache(found);
        progress?.Report($"{entries.Count:N0} osu!standard difficulties.");
    }

    /// <summary>
    /// Reads just enough of the header to list the file. Stops at [HitObjects] so a 10,000-line
    /// beatmap costs the same as a short one.
    /// </summary>
    private static BeatmapEntry? readHeader(string file, long stamp)
    {
        string artist = "", title = "", creator = "", version = "", tags = "";
        int mode = 0;

        try
        {
            using var reader = new StreamReader(file);

            for (string? line = reader.ReadLine(); line != null; line = reader.ReadLine())
            {
                if (line.StartsWith("[HitObjects]", StringComparison.Ordinal) || line.StartsWith("[TimingPoints]", StringComparison.Ordinal))
                    break;

                int colon = line.IndexOf(':');
                if (colon <= 0) continue;

                string key = line[..colon].Trim();
                string value = line[(colon + 1)..].Trim();

                switch (key)
                {
                    case "Artist": artist = value; break;
                    case "Title": title = value; break;
                    case "Creator": creator = value; break;
                    case "Version": version = value; break;
                    case "Tags": tags = value; break;
                    case "Mode": int.TryParse(value, out mode); break;
                }
            }
        }
        catch { return null; }

        if (mode != 0) return null;
        if (tags.Contains(AmplifyConverter.TAG, StringComparison.OrdinalIgnoreCase)) return null;

        // Fall back to the filename rather than hiding a difficulty whose header is incomplete:
        // if osu! lists it, this should too.
        if (version.Length == 0)
            version = versionFromFileName(file);

        if (title.Length == 0)
            title = System.IO.Path.GetFileNameWithoutExtension(file);

        return new BeatmapEntry(file, artist, title, creator, version, stamp);
    }

    /// <summary>Pulls the "[Hard]" part out of a stable filename.</summary>
    private static string versionFromFileName(string file)
    {
        string name = System.IO.Path.GetFileNameWithoutExtension(file);
        int open = name.LastIndexOf('[');
        int close = name.LastIndexOf(']');

        return close > open && open >= 0 ? name[(open + 1)..close] : "(unnamed)";
    }

    public IEnumerable<BeatmapEntry> Search(string query, int limit)
    {
        if (string.IsNullOrWhiteSpace(query))
            return entries.Take(limit);

        string[] terms = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return entries.Where(e => terms.All(t => e.Haystack.Contains(t, StringComparison.Ordinal))).Take(limit);
    }

    public int CountMatches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return entries.Count;

        string[] terms = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return entries.Count(e => terms.All(t => e.Haystack.Contains(t, StringComparison.Ordinal)));
    }

    private static List<BeatmapEntry> loadCache()
    {
        try
        {
            if (!File.Exists(CachePath)) return new List<BeatmapEntry>();

            return JsonSerializer.Deserialize<List<BeatmapEntry>>(File.ReadAllText(CachePath)) ?? new List<BeatmapEntry>();
        }
        catch { return new List<BeatmapEntry>(); }
    }

    private static void saveCache(List<BeatmapEntry> list)
    {
        try
        {
            Directory.CreateDirectory(Config.Directory);
            File.WriteAllText(CachePath, JsonSerializer.Serialize(list));
        }
        catch { /* a missing cache only costs a slower next scan */ }
    }

    /// <summary>Finds every difficulty this tool has generated under the given folder.</summary>
    public static List<string> FindGenerated(string songsFolder)
    {
        var hits = new List<string>();

        foreach (string file in Directory.EnumerateFiles(songsFolder, "*.osu", SearchOption.AllDirectories))
        {
            try
            {
                foreach (string line in File.ReadLines(file))
                {
                    if (line.StartsWith("[HitObjects]", StringComparison.Ordinal)) break;

                    if (line.StartsWith("Tags:", StringComparison.Ordinal) && line.Contains(AmplifyConverter.TAG, StringComparison.OrdinalIgnoreCase))
                    {
                        hits.Add(file);
                        break;
                    }
                }
            }
            catch { /* skip unreadable files */ }
        }

        return hits;
    }
}
