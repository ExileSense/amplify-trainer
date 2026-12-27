# Amplify Trainer

Generates wider-spaced copies of osu!standard beatmaps for **osu!stable**, in the spirit of
[osu-trainer](https://github.com/FunOrange/osu-trainer) — but adjusting spacing rather than
AR, CS or rate.

It reads a difficulty from your Songs folder, runs the "Amplify" spacing solver over it, and
writes the result back into the **same folder** as a new difficulty. Press <kbd>F5</kbd> in song
select and it's there.

![spacing](https://img.shields.io/badge/osu!-standard%20only-ff66aa) ![licence](https://img.shields.io/badge/licence-MIT-blue)

| Original | Amplify 1.5x (default) |
| :---: | :---: |
| <img src="docs/original.jpg" alt="The original difficulty in the osu! editor" width="470"> | <img src="docs/amplified.png" alt="The same section after amplifying at 1.5x" width="470"> |

The same section at the same editor zoom — objects 8 through 12 are the reference points.

A single jump, same setting:

| Original | Amplify 1.5x |
| :---: | :---: |
| <img src="docs/jump_original.jpg" alt="A jump in the original difficulty" width="250"> | <img src="docs/jump_amplified.png" alt="The same jump after amplifying at 1.5x" width="250"> |

## What to expect

- **Scores don't submit.** A modified `.osu` has a different hash, so stable treats generated maps
  as unsubmitted. Local scores still save; there's no pp and no online leaderboard. This is
  deliberate and is why no ranked play is affected.
- **No audio is copied.** Spacing doesn't touch the song, so only a small `.osu` is written next to
  the original. A generated difficulty costs a few kilobytes, not a few megabytes.
- **The game is never modified.** This tool only reads and writes beatmap files. It does not
  attach to, patch, or inject into osu!.

## Using it

1. Run `AmplifyTrainer.exe`. It tries to find your stable Songs folder; set it with **Browse…** if
   the guess is wrong.
2. Search for a map and select a difficulty.
3. Set the spacing multiplier and options, then **Generate**.
4. <kbd>F5</kbd> in song select.

Generated difficulties are named `[Insane (Amplify 1.5x)]` and tagged `amplifytrainer`, so you can
find them all by searching `amplifytrainer` in song select. **Delete generated maps** removes them;
it only ever touches `.osu` files this tool produced.

### Options

| Option | Effect |
| --- | --- |
| Spacing multiplier | Target distance between consecutive objects, 0.5x to 3.0x |
| Space streams | Also widen spacing inside streams; off leaves streams alone |
| Rotate sliders to fit | Let sliders rotate around their head to avoid edges. Slider velocity is never altered |
| Accent jump angles | Sharpen turns between jumps without creating overlaps |
| Kiai only | Only adjust objects inside kiai sections |

The realised spacing usually lands below the multiplier you ask for: the solver is bounded by the
playfield and by overlap avoidance.

## How it works

```
LegacyBeatmapDecoder(FIRST_LAZER_VERSION)   decode without flooring coordinates
  → GetPlayableBeatmap(osu!, [OsuModAmplify])  run the solver exactly as lazer does
  → StableCompat.Mutate()                      make it legal for stable
  → LegacyBeatmapEncoder                       write the .osu
```

Running the mod through `GetPlayableBeatmap` matters: lazer applies `IApplicableToBeatmap` mods
after `ApplyDefaults` and after the beatmap processor's `PostProcess`, so object scale and stacking
are already resolved when the solver runs — the same conditions it gets in-game.

`StableCompat` handles what stable can't read: coordinates are rounded to integers, times are
floored while objects shift with their timing section so nothing desnaps, and multi-segment slider
paths are collapsed to a single Bézier, because stable uses the last curve type it reads for the
whole slider. Rotation is rigid and never touches control point *types*, so a perfect-curve slider
stays a perfect curve.

Generated maps have `BeatmapID` and `BeatmapSetID` stripped so stable cannot mistake one for the
ranked original.

## Building

Requires the .NET 10 SDK. Everything else comes from NuGet.

```
dotnet build  src/AmplifyTrainer   -c Release
dotnet run   --project src/PipelineTest -c Release    # 80 checks
dotnet publish src/AmplifyTrainer -c Release \
  -p:SelfContained=true -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
```

The published exe is ~63 MB because osu.Game ships its whole asset payload. The csproj drops
`osu.Game.Resources.dll` and the video/graphics natives, none of which a file converter touches,
taking the default 197 MB publish down to 42 MB before the runtime is bundled in. Each exclusion
was verified by deleting the files and re-running the full check suite.

`src/PipelineTest` synthesises its own beatmaps, so no third-party beatmap content is committed.

## Licence

MIT — see [LICENCE](LICENCE) and [NOTICE](NOTICE). The Amplify solver originates in
[Torii](https://github.com/ShikkesoraSIM/torii) and carries ppy Pty Ltd's copyright; osu! itself is
MIT licensed by ppy.
