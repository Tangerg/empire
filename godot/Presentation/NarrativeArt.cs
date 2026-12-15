namespace Empire.Presentation;

/// <summary>Normalized placement on the unscaled illustration; never a second source of battle state.</summary>
public sealed record NarrativeLantern(string Aftermath, string Signal, string ShaderPath, float X, float Y, float HalfWidth, float HalfHeight);

public sealed class NarrativeArt
{
    public string? Cast { get; init; }
    public NarrativeLantern? Lantern { get; init; }
    public string Source { get; init; } = "";
    public string? ResourcePath
    {
        get; init;
    }
    public string? Sha256
    {
        get; init;
    }
}
