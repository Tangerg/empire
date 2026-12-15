#nullable enable
using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Godot;
using Empire.Presentation.Feedback;

namespace Empire.Presentation;

/// <summary>The ferry stop is defined by the scenario, including in old battle saves.
/// Project the same fired latch for the flame, pennant and the light in the river.</summary>
internal partial class FerryLantern : Node2D
{
    internal bool Lit { get; private set; }
    private IReadOnlyList<string> Signals { get; init; } = [];
    private float catchLight;

    internal bool PresentSignal(string signal)
    {
        if (Lit || !Signals.Contains(signal, StringComparer.Ordinal)) return false;
        Lit = true;
        QueueRedraw();
        return true;
    }

    internal void Ignite(float strength)
    {
        catchLight = strength;
        QueueRedraw();
    }
    internal Vector2 Foot { get; private init; }
    private int _wind = -1;

    internal static FerryLantern? Read(JsonObject state, string? triggerId, BoardProjection projection)
    {
        if (triggerId is null || ZoneStop.Read(state["scenario"]!.AsObject(), triggerId) is not { } stop)
            return null;
        var cell = stop.Cells.Single();
        var foot = new Vector2(cell.X + .33f, cell.Y + .96f) * BoardProjection.TileSize;
        return new FerryLantern
        {
            Name = "FerryLantern",
            Foot = foot,
            Scale = Vector2.One * .83f,
            Position = projection.Project(foot),
            Lit = stop.Fired,
            Signals = stop.Signals
        };
    }

    public override void _Process(double delta)
    {
        var next = (int)(Time.GetTicksMsec() / 185 % 8);
        if (_wind == next) return;
        _wind = next;
        QueueRedraw();
    }

    public override void _Draw()
    {
        void Ink(int x, int y, int w, int h, Color color) => DrawRect(new Rect2(x, y, w, h), color);
        var iron = new Color("36283c");
        var wood = new Color("915033");
        var edge = new Color("e99b52");
        var sun = new Color("ffe6a0");
        var wave = Math.Max(_wind, 0);
        Ink(-4,-1,11,2,new Color("20183692"));
        Ink(-4,-2,9,3,iron);
        Ink(-4,-2,6,2,new Color("bbb18d"));
        Ink(-2,-4,5,2,iron);
        Ink(-3,-3,5,1,sun);
        Ink(-1,-18,3,16,iron);
        Ink(-1,-16,1,13,edge);
        Ink(0,-16,1,13,wood);
        Ink(-2,-5,5,2,iron);
        Ink(-2,-5,3,1,edge);
        Ink(-2,-15,5,2,iron);
        Ink(-2,-15,3,1,sun);
        Ink(-3,-23,7,8,iron);
        Ink(-2,-22,5,6,Lit ? new Color("ffac23") : new Color("52607a"));
        if (Lit)
        {
            if (catchLight > 0)
            {
                var halo = new Color("#ffd485") with { A = catchLight * .64f };
                Ink(-13,-20,26,1,halo);
                Ink(0,-30,1,20,halo);
                Ink(-8,-25,3,1,halo);
                Ink(7,-16,2,2,halo);
            }
            var pulse = wave % 3;
            for (var i = 10; i > 3; --i)
                DrawCircle(new Vector2(0,-19), i + pulse * .33f, new Color(1f,.65f,.18f,.055f));
            Ink(-1,-21,3,4,new Color("fff8cd"));
            Ink(0,-22+pulse,1,4,Colors.White);
            Ink(-4+wave,-23-wave,1,1,sun);
        }
        else
        {
            Ink(-2,-22,2,1,sun);
            Ink(0,-22,2,3,new Color("83999d"));
            Ink(-1,-17,3,1,edge);
        }
        // Tiny copper hip roof, bronze finial and a white two-tailed ferry knot.
        Ink(-5,-24,11,2,iron);
        Ink(-3,-25,7,1,iron);
        Ink(-1,-27,3,2,iron);
        Ink(0,-28,1,2,sun);
        Ink(-4,-24,6,1,edge);
        Ink(-2,-25,3,1,sun);
        Ink(-6,-12,14,2,iron);
        Ink(-5,-12,11,1,edge);
        for (var x = 2; x <= 12; x++)
        {
            var y = -11 + (int)Mathf.Round(Mathf.Sin(x * .51f - wave * Mathf.Pi / 4f));
            Ink(-x,y,1,4,iron);
            Ink(-x,y,1,3,new Color("bcbbbf"));
            Ink(-x,y,1,2,Lit ? Colors.White : new Color("f9edd1"));
            if (x > 8) Ink(-x,y+1,1,1,wood);
        }
    }
}
