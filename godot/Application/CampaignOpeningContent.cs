using System.Text.Json.Nodes;
using Empire.Core.Engine;
using Empire.Presentation;
using Empire.Localization;

namespace Empire.Application;

/// <summary>Composes a single thematic opening without importing a different campaign's authored content.</summary>
public sealed record CampaignOpeningContent(BattleEngine Engine, JsonObject Level, string Root)
{
    public SessionPresentationText Presentation(GameText messages)
    {
        // The existing catalogue owns the shared bindings. Select only the identities
        // owned by the composed base packs, then add the opening's own bindings.
        var metadata = PresentationJson.Load<JsonObject>("res://data/grayflag-content-text.json");
        var families = metadata["content"]!.AsObject();
        var local = PresentationJson.Load<JsonObject>($"{Root}/content-text.json");
        foreach (var (family, entries) in families)
        {
            var declared = entries!.AsObject();
            var authored = local[family]?.AsObject();
            if (authored is not null)
                foreach (var (id, entry) in authored)
                    declared.Add(id, entry!.DeepClone());
            var canonical = Engine.Catalog.Definitions(family)
                .Select(value => value.GetProperty("id").GetString()!).ToHashSet(StringComparer.Ordinal);
            foreach (var id in declared.Select(pair => pair.Key).Where(id => !canonical.Contains(id)).ToArray())
            {
                if (authored?.ContainsKey(id) == true)
                    throw new LocalizationException($"Unknown opening text identity {family}/{id}.");
                declared.Remove(id);
            }
        }
        foreach (var (family, _) in local)
            if (!families.ContainsKey(family))
                throw new LocalizationException($"Unknown opening text family {family}.");
        return SessionPresentationText.Compose(new(Engine, messages, new Dictionary<string, string>()),
            new JsonArray(Level.DeepClone()), Godot.FileAccess.GetFileAsString($"{Root}/battle-text.json"),
            metadata.ToJsonString());
    }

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
        return new(new BattleEngine(common), PresentationJson.Load<JsonObject>($"{root}/opening-level.json"), root);
    }
}
