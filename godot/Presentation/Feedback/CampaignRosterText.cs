using System.Text.Json;
using Empire.Localization;

namespace Empire.Presentation.Feedback;

public static class CampaignRosterText
{
    public static double HealthPercent(double ratio) => Math.Floor(ratio * 100 + 0.5);

    public static string Status(GameText text, JsonElement unit, double health)
    {
        var disposition = unit.GetProperty("disposition").GetString();
        if (disposition != "available")
            return text.Format($"ui.staging.disposition.{disposition}");
        var rank = unit.TryGetProperty("rank", out var rawRank) && rawRank.ValueKind != JsonValueKind.Null
            ? rawRank.GetDouble() : 0;
        return text.Format("ui.staging.available_status", HealthPercent(health), rank);
    }
}

public sealed record CampaignRosterResultRow(string Id, string Name, string Opening, string Settled);

/// <summary>Read-only comparison between actual deployment and committed campaign roster, not battlefield departure markers.</summary>
public sealed record CampaignRosterResult(string Heading, IReadOnlyList<CampaignRosterResultRow> Rows)
{
    public static CampaignRosterResult Create(GameText text, IReadOnlyDictionary<string, string> identityNames,
        IReadOnlyDictionary<string, double> openingHealth, JsonElement committedState)
    {
        var roster = committedState.GetProperty("roster");
        var rows = openingHealth.Select(entry =>
        {
            var unit = roster.GetProperty(entry.Key);
            return new CampaignRosterResultRow(entry.Key, IdentityNames.Resolve(text, identityNames, entry.Key),
                text.Format("ui.result.roster_opening", CampaignRosterText.HealthPercent(entry.Value)),
                CampaignRosterText.Status(text, unit, unit.GetProperty("hpRatio").GetDouble()));
        }).ToArray();
        return new(text.Format("ui.result.roster_heading"), Array.AsReadOnly(rows));
    }
}
