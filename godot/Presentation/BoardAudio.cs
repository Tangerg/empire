#nullable enable
using Godot;

namespace Empire.Presentation;

/// <summary>Bound once with the stage, never with a reconstructed battle snapshot.</summary>
internal sealed class BoardAudio
{
    private readonly AudioStreamPlayer wick;
    private readonly AudioStreamPlayer cloth;
    private readonly AudioStreamPlayer impact;
    private readonly AudioStreamPlayer recovery;

    private BoardAudio(Node stage)
    {
        AudioStreamPlayer Cue(string name) =>
            stage.GetNodeOrNull<AudioStreamPlayer>(name) is { Stream: not null } player ? player
                : throw new InvalidOperationException($"Missing sound '{name}' in {stage.SceneFilePath}.");

        wick = Cue("FerryWick");
        cloth = Cue("FerryCloth");
        impact = Cue("Impact");
        recovery = Cue("Recovery");
    }

    internal static BoardAudio? Mount(Node parent, string? path)
    {
        if (path is null) return null;
        var scene = GD.Load<PackedScene>(path)
            ?? throw new InvalidOperationException($"Missing battle audio scene: {path}");
        var stage = scene.Instantiate();
        parent.AddChild(stage);
        return new BoardAudio(stage);
    }

    internal void Kindle() => wick.Play();
    internal void LowerBow() => cloth.Play();
    internal void PositiveImpact(bool healing) => (healing ? recovery : impact).Play();

    internal void CancelAction()
    {
        wick.Stop();
        cloth.Stop();
        impact.Stop();
        recovery.Stop();
    }
}
