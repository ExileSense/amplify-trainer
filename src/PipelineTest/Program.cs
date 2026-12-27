// Checks the conversion pipeline end to end. The beatmaps are synthesised here rather than
// committed, so the repository carries no third-party beatmap content.

using System.Globalization;
using System.Text;
using AmplifyTrainer;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.Formats;
using osu.Game.IO;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Osu;
using osu.Game.Rulesets.Osu.Objects;
using osuTK;

int pass = 0, fail = 0;

void Check(string name, Func<bool> f)
{
    bool ok;

    try { ok = f(); }
    catch (Exception e) { Console.WriteLine($"FAIL  {name} -> {e.GetType().Name}: {e.Message}"); fail++; return; }

    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
    if (ok) pass++; else fail++;
}

string work = Path.Combine(Path.GetTempPath(), "amplify-trainer-tests");
if (Directory.Exists(work)) Directory.Delete(work, true);
Directory.CreateDirectory(work);

// ---------------------------------------------------------------- synthetic beatmaps

string WriteMap(string folder, string file, string artist, string title, string creator, string version, string mode, bool withSliders)
{
    Directory.CreateDirectory(folder);

    var sb = new StringBuilder();
    sb.Append("osu file format v14\r\n\r\n");
    sb.Append("[General]\r\nAudioFilename: audio.mp3\r\nMode: ").Append(mode).Append("\r\n\r\n");
    sb.Append("[Metadata]\r\n")
      .Append("Title:").Append(title).Append("\r\n")
      .Append("Artist:").Append(artist).Append("\r\n")
      .Append("Creator:").Append(creator).Append("\r\n")
      .Append("Version:").Append(version).Append("\r\n")
      .Append("Tags:synthetic test\r\n\r\n");
    sb.Append("[Difficulty]\r\nHPDrainRate:5\r\nCircleSize:4\r\nOverallDifficulty:8\r\nApproachRate:9\r\n")
      .Append("SliderMultiplier:1.6\r\nSliderTickRate:1\r\n\r\n");
    sb.Append("[Events]\r\n0,0,\"bg.jpg\",0,0\r\n\r\n");
    sb.Append("[TimingPoints]\r\n0,300,4,2,0,70,1,0\r\n\r\n");
    sb.Append("[HitObjects]\r\n");

    var rng = new Random(7);
    int time = 600;

    for (int i = 0; i < 140; i++)
    {
        int x = 80 + rng.Next(0, 340);
        int y = 70 + rng.Next(0, 240);

        if (withSliders && i % 5 == 4)
        {
            // rotate through the curve types stable supports, plus one multi-segment path
            switch (i % 20)
            {
                case 4:
                    sb.Append(CultureInfo.InvariantCulture, $"{x},{y},{time},2,0,P|{x + 40}:{y + 30}|{x + 80}:{y},1,90\r\n");
                    break;

                case 9:
                    sb.Append(CultureInfo.InvariantCulture, $"{x},{y},{time},2,0,L|{x + 70}:{y + 20},1,75\r\n");
                    break;

                case 14:
                    sb.Append(CultureInfo.InvariantCulture, $"{x},{y},{time},2,0,B|{x + 30}:{y - 40}|{x + 70}:{y + 10}|{x + 95}:{y + 35},1,120\r\n");
                    break;

                default:
                    // two Bézier segments: the control point repeated marks the join
                    sb.Append(CultureInfo.InvariantCulture, $"{x},{y},{time},2,0,B|{x + 30}:{y - 30}|{x + 55}:{y}|{x + 55}:{y}|{x + 85}:{y + 30},1,130\r\n");
                    break;
            }
        }
        else
            sb.Append(CultureInfo.InvariantCulture, $"{x},{y},{time},1,0,0:0:0:0:\r\n");

        time += 150;
    }

    string path = Path.Combine(folder, file);
    File.WriteAllText(path, sb.ToString());
    return path;
}

Beatmap Load(string path)
{
    using var s = File.OpenRead(path);
    using var r = new LineBufferedReader(s);
    return new LegacyBeatmapDecoder(LegacyBeatmapEncoder.FIRST_LAZER_VERSION).Decode(r);
}

List<OsuHitObject> Playable(string path)
{
    var wb = new FlatWorkingBeatmap(Load(path));
    return wb.GetPlayableBeatmap(new OsuRuleset().RulesetInfo).HitObjects.Cast<OsuHitObject>().ToList();
}

double MeanGap(IEnumerable<OsuHitObject> objs)
{
    var list = objs.ToList();
    double total = 0;
    int n = 0;

    for (int i = 1; i < list.Count; i++)
    {
        total += Vector2.Distance(list[i].Position, list[i - 1].EndPosition);
        n++;
    }

    return n == 0 ? 0 : total / n;
}

// ---------------------------------------------------------------- conversion

foreach (bool withSliders in new[] { true, false })
{
    foreach (double mult in new[] { 1.25, 2.0 })
    {
        string label = $"{(withSliders ? "circles + sliders" : "circles only")} at {mult:0.##}x";
        Console.WriteLine($"\n--- {label} ---");

        string folder = Path.Combine(work, $"set-{(withSliders ? "s" : "c")}-{mult}");
        string source = WriteMap(folder, "Kanon - Lunar Drift (mapper) [Insane].osu", "Kanon", "Lunar Drift", "mapper", "Insane", "0", withSliders);

        string outPath;

        try { outPath = AmplifyConverter.Generate(source, new AmplifyOptions { SpacingMultiplier = mult }); }
        catch (Exception e) { Console.WriteLine($"FAIL  generate -> {e.GetType().Name}: {e.Message}"); fail++; continue; }

        Check("written next to the source", () => File.Exists(outPath) && Path.GetDirectoryName(outPath) == folder);
        Check("no .tmp left behind", () => !Directory.EnumerateFiles(folder, "*.tmp").Any());
        Check("output re-decodes", () => Load(outPath).HitObjects.Count > 0);

        var before = Playable(source);
        var after = Playable(outPath);

        Check("object count unchanged", () => before.Count == after.Count);
        Check("start times unchanged", () => before.Zip(after).All(p => Math.Abs(p.First.StartTime - p.Second.StartTime) < 1.5));

        double b = MeanGap(before), a = MeanGap(after);
        Console.WriteLine($"      mean gap {b:F1} -> {a:F1} px  (x{(b > 0 ? a / b : 0):F2})");

        // The realised figure sits below the requested multiplier: the solver is bounded by the
        // playfield and by overlap avoidance, exactly as it is in-game.
        Check("spacing increased", () => a > b * 1.02);

        Check("every coordinate written as an integer", () =>
        {
            bool inObjects = false;

            foreach (string line in File.ReadLines(outPath))
            {
                if (line.StartsWith('[')) { inObjects = line.Trim() == "[HitObjects]"; continue; }
                if (!inObjects || string.IsNullOrWhiteSpace(line)) continue;

                foreach (string p in line.Split(',').Take(2))
                {
                    if (!int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) return false;
                }
            }

            return true;
        });

        Check("objects stay inside the 512x384 playfield", () =>
            after.All(o => o.Position.X >= -5 && o.Position.X <= 517 && o.Position.Y >= -5 && o.Position.Y <= 389));

        Check("slider count and repeats preserved", () =>
        {
            var bs = before.OfType<Slider>().ToList();
            var as_ = after.OfType<Slider>().ToList();
            return bs.Count == as_.Count && bs.Zip(as_).All(p => p.First.RepeatCount == p.Second.RepeatCount);
        });

        Check("slider path lengths preserved, so SV is untouched", () =>
        {
            var bs = before.OfType<Slider>().ToList();
            var as_ = after.OfType<Slider>().ToList();
            return bs.Zip(as_).All(p => Math.Abs(p.First.Path.Distance - p.Second.Path.Distance) <= Math.Max(2.0, p.First.Path.Distance * 0.02));
        });

        Check("single-segment slider curve types survive rotation", () =>
        {
            var bs = before.OfType<Slider>().ToList();
            var as_ = after.OfType<Slider>().ToList();

            foreach (var (ob, ob2) in bs.Zip(as_))
            {
                // Multi-segment paths are legitimately collapsed to BEZIER for stable.
                if (BezierConverter.CountSegments(ob.Path.ControlPoints) > 1) continue;

                if (ob.Path.ControlPoints[0].Type != ob2.Path.ControlPoints[0].Type) return false;
            }

            return true;
        });

        Check("stable reads one curve type per slider", () =>
        {
            bool inObjects = false;

            foreach (string line in File.ReadLines(outPath))
            {
                if (line.StartsWith('[')) { inObjects = line.Trim() == "[HitObjects]"; continue; }
                if (!inObjects || string.IsNullOrWhiteSpace(line)) continue;

                string[] parts = line.Split(',');
                if (parts.Length < 6 || !parts[5].Contains('|')) continue;

                string[] tokens = parts[5].Split('|');

                for (int i = 1; i < tokens.Length; i++)
                {
                    if (!tokens[i].Contains(':')) return false;
                }
            }

            return true;
        });

        Check("no BeatmapID written, so it stays unsubmitted", () => !File.ReadLines(outPath).Any(l => l.StartsWith("BeatmapID:", StringComparison.Ordinal)));
        Check("no BeatmapSetID written", () => !File.ReadLines(outPath).Any(l => l.StartsWith("BeatmapSetID:", StringComparison.Ordinal)));
        Check("tagged for cleanup", () => File.ReadLines(outPath).Any(l => l.StartsWith("Tags:", StringComparison.Ordinal) && l.Contains(AmplifyConverter.TAG)));
        Check("difficulty name marks it", () => Load(outPath).BeatmapInfo.DifficultyName.Contains("Amplify"));
        Check("background preserved", () => Load(outPath).BeatmapInfo.Metadata.BackgroundFile == "bg.jpg");
        Check("audio untouched: only .osu files written", () => Directory.EnumerateFiles(folder).All(f => f.EndsWith(".osu", StringComparison.Ordinal)));
    }
}

// ---------------------------------------------------------------- refusals

Console.WriteLine("\n--- refusals ---");

string mania = WriteMap(Path.Combine(work, "mania"), "Kanon - Lunar Drift (mapper) [4K].osu", "Kanon", "Lunar Drift", "mapper", "4K Normal", "3", false);
Check("non-standard modes are refused with a clear message", () =>
{
    try { AmplifyConverter.Generate(mania, new AmplifyOptions()); return false; }
    catch (NotSupportedException e) { Console.WriteLine($"      threw: {e.Message}"); return e.Message.Contains("osu!standard"); }
    catch (Exception e) { Console.WriteLine($"      threw {e.GetType().Name}: {e.Message}"); return false; }
});

// ---------------------------------------------------------------- path length

Console.WriteLine("\n--- Windows path limit ---");

// osu!stable is .NET Framework: a path of 260+ characters throws PathTooLongException inside its
// Songs folder watcher and crashes the game, so the generated name has to fit.
{
    var meta = new osu.Game.Beatmaps.BeatmapMetadata
    {
        Artist = "Various Artists",
        Title = "Jump & Stream Practice",
        Author = new osu.Game.Models.RealmUser { Username = "Kailler" },
    };

    string longDiff = "mithew's Painters of the Tempest (Part II): Triptych Lux [Reveries from the Stained Glass Womb] (Amplify 1.5x)";
    string deepFolder = @"C:\Users\SpongeeeEU\AppData\Local\osu!\Songs\1234567 Various Artists - Jump & Stream Practice";

    string fitted = AmplifyConverter.FileNameFor(meta, longDiff, deepFolder);
    int total = deepFolder.Length + 1 + fitted.Length;
    Console.WriteLine($"      {total} chars total, name {fitted.Length}");
    Console.WriteLine($"      {fitted}");

    Check("a name that would overflow is shortened to fit", () => total <= AmplifyConverter.MAX_PATH_LENGTH);
    Check("the Amplify marker survives shortening", () => fitted.Contains("(Amplify 1.5x)"));
    Check("it is still a .osu file", () => fitted.EndsWith(".osu", StringComparison.Ordinal));
    Check("no invalid characters survive", () => fitted.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);

    Check("two different long names do not collide", () =>
    {
        string other = AmplifyConverter.FileNameFor(meta, longDiff.Replace("Triptych", "Quadtych"), deepFolder);
        return other != fitted && deepFolder.Length + 1 + other.Length <= AmplifyConverter.MAX_PATH_LENGTH;
    });

    Check("a short name is left exactly as it was", () =>
    {
        string shortName = AmplifyConverter.FileNameFor(meta, "Insane (Amplify 1.5x)", @"C:\osu\Songs\1 x");
        return shortName == "Various Artists - Jump & Stream Practice (Kailler) [Insane (Amplify 1.5x)].osu";
    });

    Check("an impossibly deep folder is refused with a clear message", () =>
    {
        string absurd = @"C:\" + new string('x', 250);

        try { AmplifyConverter.FileNameFor(meta, longDiff, absurd); return false; }
        catch (PathTooLongException e) { return e.Message.Contains("Songs folder"); }
    });

    Check("the written file really fits, end to end", () =>
    {
        // a real generate into a folder deep enough to force shortening
        string deep = Path.Combine(work, new string('d', 60), new string('e', 60));
        string src2 = WriteMap(deep, "m.osu", "Various Artists", "Jump & Stream Practice", "Kailler",
                               "mithew's Painters of the Tempest (Part II) Triptych Lux Reveries", "0", true);
        string written = AmplifyConverter.Generate(src2, new AmplifyOptions { SpacingMultiplier = 1.5 });
        Console.WriteLine($"      end-to-end path is {written.Length} chars");
        return File.Exists(written) && written.Length <= AmplifyConverter.MAX_PATH_LENGTH;
    });
}

// ---------------------------------------------------------------- library

Console.WriteLine("\n--- library scan ---");

string songs = Path.Combine(work, "Songs");
string setDir = Path.Combine(songs, "123 Kanon - Lunar Drift");
WriteMap(setDir, "Kanon - Lunar Drift (mapper) [Insane].osu", "Kanon", "Lunar Drift", "mapper", "Insane", "0", true);
WriteMap(setDir, "Kanon - Lunar Drift (mapper) [Extra].osu", "Kanon", "Lunar Drift", "mapper", "Extra", "0", true);
WriteMap(setDir, "Kanon - Lunar Drift (mapper) [4K].osu", "Kanon", "Lunar Drift", "mapper", "4K Normal", "3", false);

var lib = new BeatmapLibrary();
lib.Scan(songs, null, CancellationToken.None);

Check("scanner finds the osu!standard difficulties", () => lib.Entries.Count == 2);
Check("non-standard modes are skipped", () => lib.Entries.All(e => !e.Version.Contains("4K")));

string gen = AmplifyConverter.Generate(Path.Combine(setDir, "Kanon - Lunar Drift (mapper) [Insane].osu"), new AmplifyOptions { SpacingMultiplier = 1.8 });

var lib2 = new BeatmapLibrary();
lib2.Scan(songs, null, CancellationToken.None);

Check("generated maps are excluded, so they can't be amplified twice", () => lib2.Entries.Count == 2);
Check("cleanup finds exactly the generated file", () =>
{
    var hits = BeatmapLibrary.FindGenerated(songs);
    return hits.Count == 1 && hits[0] == gen;
});
Check("search matches artist, title and difficulty", () =>
    lib2.Search("kanon", 50).Count() == 2
    && lib2.Search("lunar extra", 50).Count() == 1
    && !lib2.Search("zzzzznotpresent", 50).Any());
Check("rescan reuses the cache and gives the same result", () =>
{
    var lib3 = new BeatmapLibrary();
    lib3.Scan(songs, null, CancellationToken.None);
    return lib3.Entries.Select(e => e.Path).OrderBy(x => x).SequenceEqual(lib2.Entries.Select(e => e.Path).OrderBy(x => x));
});
Check("a map edited after caching is re-read", () =>
{
    string f = Path.Combine(setDir, "Kanon - Lunar Drift (mapper) [Extra].osu");
    File.WriteAllText(f, File.ReadAllText(f).Replace("Version:Extra", "Version:EDITED"));
    File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(1));

    var lib4 = new BeatmapLibrary();
    lib4.Scan(songs, null, CancellationToken.None);
    return lib4.Entries.Any(e => e.Version == "EDITED");
});

Console.WriteLine($"\n{pass} passed, {fail} failed");
return fail == 0 ? 0 : 1;
