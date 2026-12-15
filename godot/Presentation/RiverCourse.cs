#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Empire.Core.Geometry;
using Godot;

namespace Empire.Presentation;

/// <summary>Drainage in projected map space. Underpasses and the feet of cascades
/// come from the geometry that is drawn; no painted stream can give itself water.</summary>
internal sealed class RiverCourse
{
    private readonly Vector2I size;
    private readonly Dictionary<Coord, int> wet = new();
    private readonly Dictionary<Coord, int> downstreamDistance = new();
    private readonly HashSet<(Coord Upper, Coord Lower)> drops;
    private static readonly Coord[] Edges = [new(-1, 0), new(1, 0), new(0, -1), new(0, 1)];

    internal RiverCourse(Vector2I size, Func<Coord, bool> hasWater, IReadOnlyList<int> heights,
        IEnumerable<BoardBridgeSpan> bridges, IEnumerable<PixelElevationLink> cascades)
    {
        this.size = size;
        for (var y = 0; y < size.Y; y++)
        for (var x = 0; x < size.X; x++)
        {
            var at = new Coord(x, y);
            if (hasWater(at)) wet.Add(at, heights[y * size.X + x]);
        }
        foreach (var span in bridges)
        for (var x = span.Start.X; x < span.Start.X + span.Length; x++)
            wet.Add(new Coord(x, span.Start.Y), span.WaterElevation);

        drops = cascades.Select(link => (Upper: new Coord(link.Upper[0], link.Upper[1]),
            Lower: new Coord(link.Lower[0], link.Lower[1]))).ToHashSet();
        foreach (var (upper, lower) in drops)
        {
            if (!wet.TryGetValue(upper, out var up) || !wet.TryGetValue(lower, out var down)
                || up <= down || !Neighbors(upper).Contains(lower))
                throw new InvalidOperationException($"Waterfall {upper} → {lower} must connect adjacent wet surfaces downhill.");
        }

        // Follow valid edges upstream from the valley mouth. A shortest downstream
        // distance creates one material phase across tile seams and under spans.
        var queue = new Queue<Coord>();
        foreach (var (cell, height) in wet)
            if (cell.Y == size.Y - 1 && height == 0)
            {
                queue.Enqueue(cell);
                downstreamDistance.Add(cell, 0);
            }
        while (queue.TryDequeue(out var below))
        foreach (var above in Neighbors(below))
            if (wet.TryGetValue(above, out var height) && (height == wet[below] || drops.Contains((above, below)))
                && downstreamDistance.TryAdd(above, downstreamDistance[below] + 1))
                queue.Enqueue(above);
    }

    private static IEnumerable<Coord> Neighbors(Coord cell) => Edges.Select(delta => new Coord(cell.X + delta.X, cell.Y + delta.Y));

    internal Texture2D MaterialPhase()
    {
        if (downstreamDistance.Count != wet.Count || wet.Count == 0)
            throw new InvalidOperationException("The valley material requires every water surface to reach its open downstream edge.");
        using var image = Image.CreateEmpty(size.X, size.Y, false, Image.Format.Rgb8);
        for (var y = 0; y < size.Y; y++)
        for (var x = 0; x < size.X; x++)
        {
            var at = new Coord(x, y);
            if (!wet.ContainsKey(at))
            {
                // Extend across the bank by the same sample at the nearest wet
                // center. Linear filtering then gives no false rapids at shore.
                at = downstreamDistance.Keys.MinBy(cell => Math.Abs(cell.X - x) + Math.Abs(cell.Y - y));
            }
            var run = downstreamDistance[at];
            var spray = drops.Select(drop => 1f - new Vector2(x - drop.Lower.X, y - drop.Lower.Y).Length() * .55f).DefaultIfEmpty(0).Max();
            image.SetPixel(x, y, new Color(Math.Min(run, 255) / 255f, Mathf.Clamp(spray, 0, 1), 0));
        }
        return ImageTexture.CreateFromImage(image);
    }
}
