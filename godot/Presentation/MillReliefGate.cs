#nullable enable
using System.Text.Json.Nodes;
using Godot;
using Empire.Presentation.Feedback;

namespace Empire.Presentation;

internal partial class MillReliefGate : Node2D
{
    private const float ClearHeight = .67f;
    private IReadOnlyList<string> Signals { get; init; } = [];
    private float _lift;
    internal bool Clear => _lift >= ClearHeight;
    internal Vector2 Foot { get; private init; }

    internal static MillReliefGate? Read(JsonObject state, string? triggerId, BoardProjection projection)
    {
        if (triggerId is null || ZoneStop.Read(state["scenario"]!.AsObject(), triggerId) is not { } stop)
            return null;
        var cell = stop.Cells.Single();
        var foot = new Vector2(cell.X + .56f, cell.Y + .82f) * BoardProjection.TileSize;
        return new MillReliefGate
        {
            Name = "MillReliefGate",
            Foot = foot,
            Position = projection.Project(foot),
            _lift = stop.Fired ? 1 : 0,
            Signals = stop.Signals
        };
    }

    internal bool Recognizes(string signal) => !Clear && Signals.Contains(signal, StringComparer.Ordinal);

    internal bool Present(float lift)
    {
        var wasClear = Clear;
        _lift = lift;
        QueueRedraw();
        return !wasClear && Clear;
    }

    public override void _Draw()
    {
        void Ink(int x, int y, int w, int h, string color) =>
            DrawRect(new Rect2(x, y, w, h), new Color(color));
        Ink(-19, -2, 38, 4, "4b425c");
        Ink(-17, -5, 32, 4, "b2998a");
        Ink(-15, -34, 30, 25, "2b304b");
        Ink(-13, -33, 25, 23, "373851");
        if (Clear)
        {
            DrawColoredPolygon(new Vector2[] { new(-10,-11), new(10,-11), new(14,-4), new(-14,-4) }, new Color("826d65"));
            Ink(-10, -9, 18, 1, "bcaa8e");
        }
        var raise = -Mathf.RoundToInt(16 * _lift);
        var top = -32 + raise;
        for (var x = -12; x <= 8; x += 4)
        {
            var first = Math.Max(-32, top);
            var bottom = top + 21;
            if (bottom > first)
            {
                Ink(x, first, 4, bottom - first, x % 8 == 0 ? "85604d" : "a77c57");
                Ink(x, first, 1, bottom - first, "594453");
            }
        }
        if (-18 + raise >= -32)
        {
            Ink(-12, -18 + raise, 24, 3, "39394e");
            Ink(-12, -18 + raise, 24, 1, "bc9868");
        }
        Ink(-18, -35, 6, 32, "695c72");
        Ink(12, -35, 6, 32, "53485f");
        for (var y = -31; y < -4; y += 4)
        {
            Ink(-17, y, 3, 2, "bc9f8f");
            Ink(13, y, 3, 2, "877789");
            Ink(-18, y + 2, 5, 1, "53475b");
            Ink(12, y + 2, 5, 1, "3d364e");
        }
        Ink(-19, -39, 38, 5, "786b78");
        Ink(-19, -39, 38, 1, "d5bb9b");
        Ink(-17, -34, 35, 2, "b19b8f");
        Ink(-11, -43, 22, 4, "363953");
        Ink(-10, -42, 20, 2, "a47e55");
        Ink(2, -45, 4, 5, "d0ad73");
        Ink(16, -28, 5, 4, "514352");
        Ink(17, -27, 7, 2, Clear ? "e0b475" : "a86d4e");
    }
}
