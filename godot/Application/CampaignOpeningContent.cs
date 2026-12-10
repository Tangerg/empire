using System.Text.Json.Nodes;
using Empire.Core.Engine;
using Empire.Presentation;

namespace Empire.Application;

/// <summary>Composes a single thematic opening without importing a different campaign's authored content.</summary>
public sealed record CampaignOpeningContent(BattleEngine Engine, JsonObject Level)
{
    public static CampaignOpeningContent Load(string candidateId)
    {
        if (candidateId is not ("candidate-02" or "candidate-03"))
            throw new ArgumentException("Unknown standalone campaign opening.", nameof(candidateId));
        var root = $"res://data/campaigns/{candidateId}";
        var packs = PresentationJson.Load<JsonArray>("res://data/content-packs.json");
        var common = new JsonArray(packs.OfType<JsonObject>()
            .Where(pack => pack["id"]!.GetValue<string>() is "empire.common" or "empire.ancient-empires")
            .Select(pack => pack.DeepClone()).ToArray());
        common.Add(PresentationJson.Load<JsonObject>($"{root}/content-pack.json"));
        return new(new BattleEngine(common), PresentationJson.Load<JsonObject>($"{root}/opening-level.json"));
    }
}
