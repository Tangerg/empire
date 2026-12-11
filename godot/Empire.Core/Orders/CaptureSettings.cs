using System.Text.Json.Nodes;
using Empire.Core.State;

namespace Empire.Core.Orders;

internal sealed record CaptureSettings(bool Instant, double Required, double BaseContribution)
{
    internal const string DefaultMode = "instant";
    internal const double DefaultRequired = 100;
    internal const double DefaultContribution = 100;

    internal static CaptureSettings Read(JsonObject rules)
    {
        var mode = rules["captureMode"] is { } value ? StateJson.Text(value, "captureMode") : DefaultMode;
        var required = StateJson.Number(rules, "captureThreshold", DefaultRequired);
        var contribution = StateJson.Number(rules, "captureContribution", DefaultContribution);
        if (mode is not ("instant" or "progressive"))
            throw new DomainInvariantException($"Unknown capture mode '{mode}'.");
        if (required <= 0 || contribution <= 0)
            throw new DomainInvariantException("Capture threshold and contribution must be positive.");
        return new(mode == "instant", required, contribution);
    }
}
