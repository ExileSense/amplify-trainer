using osu.Game.Beatmaps;
using osu.Game.Beatmaps.Timing;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Objects.Types;
using osuTK;

namespace AmplifyTrainer;

/// <summary>
/// Makes a lazer-side beatmap safe to write back out as a stable .osu.
/// <para>
/// This mirrors <c>LegacyBeatmapExporter.MutateBeatmap</c> in osu.Game/Database/LegacyBeatmapExporter.cs,
/// which is <c>protected</c> on a class whose constructor creates "exports" and "files" directories as a
/// side effect. Rather than subclass it and litter the disk, the logic is reproduced here. If lazer's
/// version changes, re-sync this.
/// </para>
/// </summary>
public static class StableCompat
{
    public static void Mutate(IBeatmap beatmap)
    {
        // Limit grid sizes to those stable knows about. IBeatmap's setter is internal to osu.Game,
        // so this only applies when the concrete type is reachable; it is an editor-only field, and
        // nothing about playing the map depends on it.
        if (beatmap is Beatmap concrete)
        {
            if (concrete.GridSize >= 24)
                concrete.GridSize = 32;
            else if (concrete.GridSize >= 12)
                concrete.GridSize = 16;
            else if (concrete.GridSize >= 6)
                concrete.GridSize = 8;
            else
                concrete.GridSize = 4;
        }

        // Truncate timing points first, moving everything in each timing section with them so nothing desnaps.
        for (int i = 0; i < beatmap.ControlPointInfo.TimingPoints.Count; i++)
        {
            var timingPoint = beatmap.ControlPointInfo.TimingPoints[i];
            double offset = Math.Floor(timingPoint.Time) - timingPoint.Time;
            double nextTimingPointTime = i + 1 < beatmap.ControlPointInfo.TimingPoints.Count
                ? beatmap.ControlPointInfo.TimingPoints[i + 1].Time
                : double.PositiveInfinity;

            foreach (var controlPoint in beatmap.ControlPointInfo.AllControlPoints.Where(o => o.Time >= timingPoint.Time && o.Time < nextTimingPointTime))
                controlPoint.Time += offset;

            foreach (var hitObject in beatmap.HitObjects.Where(o => o.StartTime >= timingPoint.Time && o.StartTime < nextTimingPointTime))
                hitObject.StartTime += offset;
        }

        foreach (var controlPoint in beatmap.ControlPointInfo.AllControlPoints)
            controlPoint.Time = Math.Floor(controlPoint.Time);

        for (int i = 0; i < beatmap.Breaks.Count; i++)
            beatmap.Breaks[i] = new BreakPeriod(Math.Floor(beatmap.Breaks[i].StartTime), Math.Floor(beatmap.Breaks[i].EndTime));

        foreach (var hitObject in beatmap.HitObjects)
        {
            // End time before start time, because it depends on it.
            if (hitObject is IHasDuration hasDuration && hitObject is not IHasPath)
                hasDuration.Duration = Math.Floor(hasDuration.EndTime) - Math.Floor(hitObject.StartTime);

            hitObject.StartTime = Math.Floor(hitObject.StartTime);

            // Stable reads integer coordinates. This is where amplified positions get snapped.
            if (hitObject is IHasXPosition hasXPosition)
                hasXPosition.X = MathF.Round(hasXPosition.X);

            if (hitObject is IHasYPosition hasYPosition)
                hasYPosition.Y = MathF.Round(hasYPosition.Y);

            if (hitObject is not IHasPath hasPath) continue;

            // stable uses the last non-empty curve type it reads for the whole slider, so a trailing
            // control point with a different type would mangle an otherwise single-segment path.
            if (hasPath.Path.ControlPoints.Count > 1)
                hasPath.Path.ControlPoints[^1].Type = null;

            if (BezierConverter.CountSegments(hasPath.Path.ControlPoints) <= 1
                && hasPath.Path.ControlPoints[0].Type!.Value.Degree == null)
            {
                // Single segment: keep the curve type (rotation preserves it) and just round.
                for (int i = 0; i < hasPath.Path.ControlPoints.Count; i++)
                {
                    hasPath.Path.ControlPoints[i].Position = new Vector2(
                        MathF.Round(hasPath.Path.ControlPoints[i].Position.X),
                        MathF.Round(hasPath.Path.ControlPoints[i].Position.Y));
                }

                continue;
            }

            var convertedToBezier = BezierConverter.ConvertToModernBezier(hasPath.Path.ControlPoints);

            hasPath.Path.ControlPoints.Clear();

            for (int i = 0; i < convertedToBezier.Count; i++)
            {
                var convertedPoint = convertedToBezier[i];

                var position = new Vector2(
                    MathF.Round(convertedPoint.Position.X),
                    MathF.Round(convertedPoint.Position.Y));

                // stable supports only one curve type spec per slider, stated once at the start.
                hasPath.Path.ControlPoints.Add(new PathControlPoint(position, i == 0 ? PathType.BEZIER : null));

                // stable marks a new segment by repeating its first control point.
                if (convertedPoint.Type == PathType.BEZIER && i > 0)
                    hasPath.Path.ControlPoints.Add(new PathControlPoint(position));
            }
        }
    }
}
