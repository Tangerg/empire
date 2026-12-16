#nullable enable
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Empire.Presentation.Tactical;

namespace Empire.Presentation;

/// <summary>One session projection, drawn in the source range/path and cursor planes.</summary>
public partial class BoardOverlay : Node2D
{
    private TacticalSelectionOverlay? _tactical;
    private BoardProjection? _projection;
    private BoardCell[] _unseen = [];
    private BoardCell[] _objective = [];
    internal IReadOnlyList<BoardCell> ObjectiveCells => System.Array.AsReadOnly(_objective);
    private KeyValuePair<BoardCell, double>[] _incoming = [];
    private FrozenSet<BoardCell> _interactiveCells = FrozenSet<BoardCell>.Empty;
    private BoardDecorations? _resources;
    private Texture2D? _objectivePin;
    private string? _decorationPath;
    private readonly List<BoardRangePlane> _ranges = new();
    private readonly Dictionary<int, BoardSurfacePatch[]> _rangePatches = new();
    private readonly Dictionary<int, FrozenSet<BoardCell>> _rangeCells = new();
    private readonly Dictionary<int, (int Start, int End)> _rangeIntervals = new();
    internal int RangeDepth => _ranges.Count == 0 ? -2 : _ranges[0].ZIndex;
    internal int OwnedTextureCount => _resources?.TextureCount ?? 0;

    public override void _EnterTree()
    {
        _resources = new(BoardDecorationDocument.Load(_decorationPath));
        ZIndex = 3000;
        TextureFilter = TextureFilterEnum.Linear;
        if (_projection is not null)
            _projection.DepthPartitionsChanged += RebuildRangePlanes;
        RebuildRangePlanes();
    }
    public void ConfigureDecorations(string? path, string? objectivePin = null)
    {
        _objectivePin = objectivePin is null ? null
            : GD.Load<Texture2D>(objectivePin) ?? throw new System.InvalidOperationException($"Missing objective pin: {objectivePin}");
        if (_decorationPath == path)
            return;
        _decorationPath = path;
        if (!IsInsideTree())
            return;
        var replacement = new BoardDecorations(BoardDecorationDocument.Load(path));
        RenderingServer.CanvasItemClear(GetCanvasItem());
        foreach (var plane in _ranges)
            RenderingServer.CanvasItemClear(plane.GetCanvasItem());
        _resources?.Dispose();
        _resources = replacement;
        RedrawPlanes();
    }
    public override void _ExitTree()
    {
        // Clear retained draw commands before releasing the textures they reference.
        RenderingServer.CanvasItemClear(GetCanvasItem());
        if (_projection is not null)
            _projection.DepthPartitionsChanged -= RebuildRangePlanes;
        ClearRangePlanes();
        _resources?.Dispose();
        _resources = null;
    }
    public void ShowPublicState(BoardProjection projection, IReadOnlySet<BoardCell> interactiveCells, IReadOnlySet<BoardCell>? visible,
        IReadOnlyDictionary<BoardCell, double>? incoming)
    {
        var changed = !ReferenceEquals(_projection, projection);
        System.ArgumentNullException.ThrowIfNull(projection);
        if (changed && IsInsideTree() && _projection is not null)
            _projection.DepthPartitionsChanged -= RebuildRangePlanes;
        _projection = projection;
        if (changed && IsInsideTree())
        {
            _projection.DepthPartitionsChanged += RebuildRangePlanes;
            RebuildRangePlanes();
        }
        var unseen = visible is null ? System.Array.Empty<BoardCell>() : interactiveCells.Where(cell => !visible.Contains(cell))
            .OrderBy(cell => cell.Y).ThenBy(cell => cell.X).ToArray();
        var nextIncoming = incoming?.ToArray() ?? [];
        var rangesChanged = changed || !_interactiveCells.SetEquals(interactiveCells) || !_unseen.SequenceEqual(unseen) || !_incoming.SequenceEqual(nextIncoming);
        _interactiveCells = interactiveCells.ToFrozenSet();
        _unseen = unseen;
        _incoming = nextIncoming;
        if (rangesChanged)
            RedrawPlanes();
    }
    public void ShowTactical(TacticalSelectionOverlay projection)
    {
        var before = _tactical;
        _tactical = projection;
        if (before is null || before.Selected != projection.Selected || before.Cursor != projection.Cursor)
            QueueRedraw();
        if (before is null || !before.Move.SequenceEqual(projection.Move)
            || !before.Attack.SequenceEqual(projection.Attack) || !before.Helpful.SequenceEqual(projection.Helpful)
            || !before.Controlled.SequenceEqual(projection.Controlled) || !before.Threat.SequenceEqual(projection.Threat)
            || !before.Path.SequenceEqual(projection.Path))
            foreach (var plane in _ranges)
                plane.QueueRedraw();
    }
    public void ShowObjective(IReadOnlyList<BoardCell> cells)
    {
        if (_objective.SequenceEqual(cells))
            return;
        _objective = cells.ToArray();
        RedrawPlanes();
    }

    private void RedrawPlanes()
    {
        QueueRedraw();
        foreach (var plane in _ranges)
            plane.QueueRedraw();
    }
    private void ClearRangePlanes()
    {
        foreach (var plane in _ranges)
        {
            RenderingServer.CanvasItemClear(plane.GetCanvasItem());
            plane.OwnerOverlay = null;
            RemoveChild(plane);
            plane.Free();
        }
        _ranges.Clear();
        _rangePatches.Clear();
        _rangeCells.Clear();
        _rangeIntervals.Clear();
    }
    private void RebuildRangePlanes()
    {
        if (_projection is null)
        {
            ClearRangePlanes();
            return;
        }
        var planes = new List<BoardRangePlane>();
        var candidates = new Dictionary<int, BoardSurfacePatch[]>();
        var intervals = new Dictionary<int, (int Start, int End)>();
        try
        {
            foreach (var partition in _projection.DepthPartitions)
            {
                var depth = _projection.LayerAtDepth(partition.StartDepth, BoardDepthLayer.Range);
                var patches = partition.Patches.Where(patch => _projection.IsInteractiveCell(patch.Source.Cell)).ToArray();
                if (patches.Length == 0) continue;
                candidates.Add(depth, patches);
                intervals.Add(depth, (partition.StartDepth, partition.EndDepthExclusive));
                planes.Add(new BoardRangePlane
                {
                    Name = $"SourceRangeAndPath_{depth}",
                    OwnerOverlay = this,
                    ZAsRelative = false,
                    ZIndex = depth,
                });
            }
        }
        catch
        {
            foreach (var plane in planes)
                plane.Free();
            throw;
        }
        ClearRangePlanes();
        foreach (var pair in candidates)
        {
            _rangePatches.Add(pair.Key, pair.Value);
            _rangeCells.Add(pair.Key, pair.Value.Select(patch => new BoardCell(patch.Source.Cell.X, patch.Source.Cell.Y)).ToFrozenSet());
        }
        foreach (var pair in intervals)
            _rangeIntervals.Add(pair.Key, pair.Value);
        foreach (var plane in planes)
        {
            _ranges.Add(plane);
            AddChild(plane);
        }
    }
    internal bool Contains(BoardCell cell) => _interactiveCells.Contains(cell);
    internal IEnumerable<(string Role, BoardCell Cell)> RangeOrder()
    {
        if (_tactical is { } before)
        {
            foreach (var cell in before.Threat.Where(Contains))
                yield return ("threat", cell);
            foreach (var cell in before.Controlled.Where(Contains))
                yield return ("controlled", cell);
        }
        foreach (var pair in _incoming.Where(pair => Contains(pair.Key)))
            yield return ("incoming", pair.Key);
        if (_tactical is { } tactical)
        {
            foreach (var cell in tactical.Move.Where(cell => Contains(cell) && !tactical.Attack.Contains(cell)))
                yield return ("move", cell);
            foreach (var cell in tactical.Helpful.Where(Contains))
                yield return ("heal", cell);
            foreach (var cell in tactical.Attack.Where(Contains))
                yield return ("attack", cell);
        }
        foreach (var cell in _unseen.Where(Contains))
            yield return ("fog", cell);
        if (_resources?.HasSpot("objective") == true)
            foreach (var cell in _objective.Where(Contains))
                yield return ("objective", cell);
    }
    internal void DrawRanges(Node2D canvas)
    {
        if (_resources is null || _projection is null)
            return;
        var localRanges = RangeOrder().Where(item => _rangeCells[canvas.ZIndex].Contains(item.Cell)).ToArray();
        foreach (var group in localRanges.GroupBy(item => item.Role))
            BoardDecorations.DrawProjected(canvas, _resources.Spot(group.Key),
                group.Select(item => new Vector2(item.Cell.X * 32, item.Cell.Y * 32)).ToArray(), _rangePatches[canvas.ZIndex]);
        foreach (var (role, cell) in localRanges)
        {
            if (role == "incoming" && _projection.Depth(new(cell.X * 32 + 16, cell.Y * 32 + 16)) >= _rangeIntervals[canvas.ZIndex].Start
                && _projection.Depth(new(cell.X * 32 + 16, cell.Y * 32 + 16)) < _rangeIntervals[canvas.ZIndex].End)
            {
                var text = _incoming.First(pair => pair.Key == cell).Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var font = ThemeDB.FallbackFont;
                var width = font.GetStringSize(text, fontSize: 11).X;
                canvas.DrawString(font, _projection.Project(new(cell.X * 32 + 16, cell.Y * 32 + 20)) - new Vector2(width / 2, 0), text, fontSize: 11, modulate: new Color("#2a1a00"));
            }
        }
        if (_tactical is { Path.Count: >= 2 } tactical && _resources.Path(tactical.Path) is { } path)
            DrawDecoration(canvas, path, Vector2.Zero);
    }
    public override void _Draw()
    {
        if (_resources is null || _projection is null)
            return;
        // Public task geometry sits above fog without exposing actors or terrain facts.
        // Use the authored surface triangles, not a second square/isometric projection.
        foreach (var cell in _resources.HasSpot("objective") ? System.Array.Empty<BoardCell>() : _objective.Where(Contains))
        {
            var triangles = _projection.Triangles.Where(triangle => triangle.Cell.X == cell.X && triangle.Cell.Y == cell.Y);
            var edges = triangles.SelectMany(triangle => new[]
            {
                (A: triangle.ProjectedA, B: triangle.ProjectedB),
                (A: triangle.ProjectedB, B: triangle.ProjectedC),
                (A: triangle.ProjectedC, B: triangle.ProjectedA)
            }).ToArray();
            foreach (var edge in edges.Where(edge => edges.Count(other =>
                other.A == edge.A && other.B == edge.B || other.A == edge.B && other.B == edge.A) == 1))
            {
                DrawLine(edge.A, edge.B, new Color("#30251c"), 4, true);
                DrawLine(edge.A, edge.B, new Color("#ffe39a"), 2, true);
            }
        }
        // A single focused landmark gets a small overhead chevron, while the
        // ground corners remain correctly occluded by the standing artwork.
        if (_resources.HasSpot("objective") && _objective.Length == 1 && Contains(_objective[0]))
        {
            var cell = _objective[0];
            var point = _projection.CellContact(new(cell.X, cell.Y)) + new Vector2(0, -45);
            if (_objectivePin is { } pin)
                DrawTextureRect(pin, new Rect2(point + new Vector2(-7, -14), new Vector2(14, 14)), false);
            else
            {
                DrawColoredPolygon([point + new Vector2(-6, -9), point + new Vector2(6, -9),
                    point + new Vector2(0, 0)], new Color("#402d19"));
                DrawColoredPolygon([point + new Vector2(-4, -7), point + new Vector2(4, -7),
                    point + new Vector2(0, -2)], new Color("#ffe39a"));
            }
        }
        if (_tactical?.Selected is { } selected && Contains(selected))
            DrawRing("selection", selected);
        if (_tactical?.Cursor is { } cursor && Contains(cursor))
            DrawRing("cursor", cursor);
    }
    private static readonly Vector2 RingFoot = new(16, 31);

    // Selection is a player-facing reticle, not another piece of paving. The same
    // contact as the drawn actor anchors it even on a tile spanning two elevations.
    private void DrawRing(string role, BoardCell cell)
    {
        var drawing = _resources!.Ring(role);
        if (!_resources.UprightRings)
        {
            DrawDecoration(this, drawing, ContactRingOffset(cell));
            return;
        }
        var anchor = _projection!.CellContact(new(cell.X, cell.Y));
        var rect = new Rect2(anchor - RingFoot + drawing.Bounds.Position, drawing.Bounds.Size);
        DrawTextureRect(drawing.Texture, rect, false, new Color(1, 1, 1, drawing.Opacity));
    }

    internal Vector2 ContactRingOffset(BoardCell cell) =>
        _projection!.LogicalCellContact(new(cell.X, cell.Y)) - RingFoot;

    private void DrawDecoration(Node2D canvas, BoardDecorations.Drawing drawing, Vector2 offset)
    {
        if (_projection is not null)
            BoardDecorations.DrawProjected(canvas, drawing, [offset],
                canvas == this ? _projection.DepthPatches : _rangePatches[canvas.ZIndex]);
    }
}
