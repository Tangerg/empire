#nullable enable
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Godot;
using Empire.Presentation.Feedback;

namespace Empire.Presentation;

/// <summary>The scenario owns the signal; authored textures own the lamp and the response art.</summary>
internal partial class FerryLantern : Node2D
{
    private Texture2D litFrame = null!;
    private Sprite2D lantern = null!;
    private Sprite2D halo = null!;
    private IReadOnlyList<string> signals = [];
    internal bool Lit { get; private set; }
    internal Vector2 Foot { get; private init; }
    internal Texture2D AnswerCloth { get; private init; } = null!;

    // Hold the four native resources for the configured battlefield, not for a
    // transient state projection that gets queued for deletion on every receipt.
    internal sealed record Skin(string Trigger, Vector2 Foot, Texture2D Unlit, Texture2D Lit,
        Texture2D Glow, Texture2D AnswerCloth)
    {
        internal static Skin? Load(AuthoredScene scene)
        {
            if (scene.LanternTrigger is not { } id) return null;
            var art = scene.FerryArt ?? throw new InvalidOperationException("A ferry signal needs authored lamp art.");
            if (art.Foot.Length != 2)
                throw new InvalidOperationException("The ferry lamp needs a shore-side ground contact.");
            var foot = new Vector2(art.Foot[0], art.Foot[1]) * BoardProjection.TileSize;
            if (!foot.IsFinite()) throw new InvalidOperationException("The ferry lamp contact must be finite.");
            Texture2D Texture(string path) => GD.Load<Texture2D>(path)
                ?? throw new InvalidOperationException($"Missing authored ferry art: {path}");
            var unlit = Texture(art.Unlit);
            var lit = Texture(art.Lit);
            if (lit.GetSize() != unlit.GetSize())
                throw new InvalidOperationException("Lamp states must use one shared frame and ground contact.");
            return new(id, foot, unlit, lit, Texture(art.Glow), Texture(art.AnswerCloth));
        }
    }

    internal static FerryLantern? Read(JsonObject state, Skin? skin, BoardProjection projection)
    {
        if (skin is null || ZoneStop.Read(state["scenario"]!.AsObject(), skin.Trigger) is not { } stop)
            return null;
        var foot = skin.Foot;
        if (!projection.IsInteractiveCell(new(
                Mathf.FloorToInt(foot.X / BoardProjection.TileSize), Mathf.FloorToInt(foot.Y / BoardProjection.TileSize))))
            throw new InvalidOperationException("The ferry lamp needs a real dry-bank contact.");
        var unlit = skin.Unlit;
        var lit = skin.Lit;
        var result = new FerryLantern
        {
            Name = "FerryLantern", Foot = foot, Position = projection.Project(foot),
            Lit = stop.Fired, signals = stop.Signals, litFrame = lit,
            AnswerCloth = skin.AnswerCloth
        };
        result.halo = new Sprite2D
        {
            Name = "AuthoredIgnition", Texture = skin.Glow, Visible = false,
            Position = new Vector2(0, -22), Scale = Vector2.One * .5f, TextureFilter = TextureFilterEnum.Nearest
        };
        result.lantern = new Sprite2D
        {
            Name = "AuthoredLantern", Texture = stop.Fired ? lit : unlit, Centered = false,
            Offset = new(-unlit.GetWidth() / 2f, -unlit.GetHeight()), Scale = Vector2.One * .5f,
            TextureFilter = TextureFilterEnum.Nearest
        };
        result.AddChild(result.halo);
        result.AddChild(result.lantern);
        return result;
    }

    internal bool PresentSignal(string signal)
    {
        if (Lit || !signals.Contains(signal, StringComparer.Ordinal)) return false;
        Lit = true;
        lantern.Texture = litFrame;
        return true;
    }

    internal void Ignite(float strength)
    {
        halo.Visible = strength > .001f;
        halo.Modulate = new Color(1, 1, 1, strength);
    }
}
