using System.Globalization;
using Empire.Localization;
using Empire.Presentation.Feedback;
using System.Text.Json;
using System.Text.Json.Nodes;
using Empire.Core.Determinism;

namespace Empire.Presentation;

public sealed record CampaignStagingUnit(string Id, string UnitType, string Name, string Status,
    string? ActorKey, NarrativeArt? Portrait, double? OpeningHealth = null);
public sealed record CampaignStagingResource(string Id, string Label, string Amount);
public sealed record CampaignStagingRelation(string Id, string Label, string Amount, double Fill);

/// <summary>Detached presentation of campaign facts and source adapter metadata, never a campaign transition.</summary>
public sealed class CampaignStagingView
{
    public string ReadingHint
    {
        get;
    }
    public string ExitLabel
    {
        get;
    }
    public string ProgressLabel
    {
        get;
    }
    public string LevelId
    {
        get;
    }
    public string CampaignTitle
    {
        get;
    }
    public string ChapterHeading
    {
        get;
    }
    public string Progress
    {
        get;
    }
    public int CompletedBattles
    {
        get;
    }
    public int BattleTotal
    {
        get;
    }
    public string Eyebrow
    {
        get;
    }
    public string Title
    {
        get;
    }
    public string Description
    {
        get;
    }
    public string ActionNote
    {
        get;
    }
    public string StartLabel
    {
        get;
    }
    public NarrativeArt ChapterArt
    {
        get;
    }
    public NarrativeArt? BriefingArt
    {
        get;
    }
    public IReadOnlyList<CampaignStagingUnit> Roster
    {
        get;
    }
    public IReadOnlyList<CampaignStagingResource> Resources
    {
        get;
    }
    public IReadOnlyList<CampaignStagingRelation> Relations
    {
        get;
    }
    public string RosterHeading
    {
        get;
    }
    public string StateHeading
    {
        get;
    }
    public string EmptyResources
    {
        get;
    }
    public string EmptyRelations
    {
        get;
    }
    public string EnteringBattleLabel { get; }
    public string ArtworkFailureLabel
    {
        get;
    }

    internal CampaignStagingView(GameText text, string levelId, string campaignTitle, string chapterHeading, string progress,
        int completedBattles, int battleTotal, string eyebrow, string title, string description, string actionNote, string startLabel,
        NarrativeArt chapterArt, NarrativeArt? briefingArt, IEnumerable<CampaignStagingUnit> roster,
        IEnumerable<CampaignStagingResource> resources, IEnumerable<CampaignStagingRelation> relations)
    {
        EnteringBattleLabel = text.Format("ui.staging.entering_battle");
        ReadingHint = text.Format("ui.campaign.reading_hint");
        ExitLabel = text.Format("ui.campaign.exit");
        ProgressLabel = text.Format("ui.campaign.progress");
        RosterHeading = text.Format("ui.staging.roster_heading");
        StateHeading = text.Format("ui.staging.state_heading");
        EmptyResources = text.Format("ui.staging.empty_resources");
        EmptyRelations = text.Format("ui.staging.empty_relations");
        ArtworkFailureLabel = text.Format("error.presentation.artwork_unavailable");
        LevelId = levelId;
        CampaignTitle = campaignTitle;
        ChapterHeading = chapterHeading;
        Progress = progress;
        CompletedBattles = completedBattles;
        BattleTotal = battleTotal;
        Eyebrow = eyebrow;
        Title = title;
        Description = description;
        ActionNote = actionNote;
        StartLabel = startLabel;
        ChapterArt = chapterArt;
        BriefingArt = briefingArt;
        Roster = Array.AsReadOnly(roster.ToArray());
        Resources = Array.AsReadOnly(resources.ToArray());
        Relations = Array.AsReadOnly(relations.ToArray());
    }
}

public sealed record CampaignStagingText(GameText Messages, BattleText Battle, Func<string, string> IdentityName);

public static class CampaignStaging
{
    public static CampaignStagingView Create(CampaignStagingText presentationText, PortraitCatalog portraitCatalog, JsonElement state, JsonElement battleNode, JsonElement level,
        JsonElement metadata, bool hasPendingRequest, IReadOnlyDictionary<string, double> openingHealth,
        Func<string, string, NarrativeArt?>? scenePortrait = null)
    {
        var text = presentationText.Messages;
        if (metadata.GetProperty("schema").GetInt32() != 3)
            throw new InvalidOperationException("Unsupported campaign staging metadata schema.");
        var id = Text(level.GetProperty("id"));
        if (Text(battleNode.GetProperty("type")) != "battle" || Text(battleNode.GetProperty("level")) != id ||
            Text(battleNode.GetProperty("id")) != Text(state.GetProperty("currentNode")))
            throw new InvalidOperationException("Staging level and current battle node do not match.");
        var presentation = metadata.GetProperty("levels").GetProperty(id);
        // A full-bleed stage is one shared illustration, not another copy of the
        // briefing in a second inset. Other chapters still have two different images.
        var fullStage = presentation.TryGetProperty("scene", out var scene);
        var chapterArt = Art(fullStage ? metadata.GetProperty("storyScenes").GetProperty(Text(scene))
            : presentation.GetProperty("chapterArt"));
        var completed = state.GetProperty("battleHistory").GetArrayLength();
        var battleTotal = metadata.GetProperty("battleTotal").GetInt32();
        var chapter = presentation.GetProperty("chapter").GetInt32();
        var order = presentation.GetProperty("order").GetInt32();
        var chapterKey = Text(metadata.GetProperty("chapters").GetProperty(chapter.ToString(CultureInfo.InvariantCulture)).GetProperty("titleKey"));
        var bindings = battleNode.TryGetProperty("rosterBindings", out var declared)
            ? declared.EnumerateArray().ToArray() : Array.Empty<JsonElement>();
        var joins = metadata.GetProperty("joinAfter");
        var portraits = metadata.GetProperty("portraits");
        var roster = new List<CampaignStagingUnit>();
        foreach (var entry in state.GetProperty("roster").EnumerateObject())
        {
            var unit = entry.Value;
            var unitId = Text(unit.GetProperty("id"));
            if (joins.TryGetProperty(unitId, out var after) && after.GetDouble() > completed)
                continue;
            var type = Text(unit.GetProperty("unitType"));
            var disposition = Text(unit.GetProperty("disposition"));
            var binding = bindings.FirstOrDefault(candidate => Text(candidate.GetProperty("campaignUnit")) == unitId);
            var health = disposition == "available" && binding.ValueKind != JsonValueKind.Undefined
                ? openingHealth[unitId] : unit.GetProperty("hpRatio").GetDouble();
            var status = CampaignRosterText.Status(text, unit, health);
            var registered = portraits.TryGetProperty(unitId, out var portrait);
            var idForArt = registered ? Text(portrait) : unitId;
            var face = chapterArt.Cast is { } cast ? scenePortrait?.Invoke(cast, idForArt) : null;
            face ??= registered ? portraitCatalog.Resolve(idForArt) : null;
            roster.Add(new CampaignStagingUnit(unitId, type, presentationText.IdentityName(unitId), status,
                binding.ValueKind == JsonValueKind.Undefined ? null : Text(binding.GetProperty("levelUnitKey")),
                face, disposition == "available" && binding.ValueKind != JsonValueKind.Undefined ? health : null));
        }
        var resources = state.GetProperty("resources").EnumerateObject().Select(entry =>
            new CampaignStagingResource(entry.Name, Label(text, metadata.GetProperty("resourceLabelKeys"), entry.Name), Text(entry.Value)));
        var relations = state.GetProperty("relations").EnumerateObject().Where(entry => entry.Value.GetDouble() != 0).Take(5).Select(entry =>
        {
            var amount = entry.Value.GetDouble();
            return new CampaignStagingRelation(entry.Name, Label(text, metadata.GetProperty("relationLabelKeys"), entry.Name),
                (amount > 0 ? "+" : "") + Text(entry.Value), Math.Clamp((amount + 3) / 6, 0, 1));
        });
        return new CampaignStagingView(text, id, text.Format(Text(metadata.GetProperty("titleKey"))),
            text.Format("ui.campaign.chapter_heading", chapter, text.Format(chapterKey)), $"{Number(completed)}/{Number(battleTotal)}",
            completed, battleTotal, text.Format("ui.staging.eyebrow", order, battleTotal),
            presentationText.Battle.LevelTitle(id), presentationText.Battle.LevelDescription(id),
            text.Format(id == "c01-01"
                ? hasPendingRequest ? "ui.staging.crossing_reentry" : "ui.staging.crossing_initial"
                : hasPendingRequest ? "ui.staging.reentry_note" : "ui.staging.initial_note"),
            text.Format(hasPendingRequest ? "ui.staging.reenter" : "ui.staging.start"),
            chapterArt, fullStage || presentation.GetProperty("briefingArt").ValueKind == JsonValueKind.Null ? null : Art(presentation.GetProperty("briefingArt")),
            roster, resources, relations);
    }

    private static readonly JsonSerializerOptions ArtOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static NarrativeArt Art(JsonElement value) => value.Deserialize<NarrativeArt>(ArtOptions)
        ?? throw new InvalidOperationException("Missing campaign artwork metadata.");
    private static string Label(GameText text, JsonElement keys, string id)
    {
        if (!keys.TryGetProperty(id, out var key))
            throw new InvalidOperationException($"Campaign label is not authored: {id}.");
        return text.Format(Text(key));
    }
    private static string Text(JsonElement value) => value.ValueKind == JsonValueKind.String
        ? EcmaJson.ReadString(EcmaJson.Parse(value.GetRawText())) : EcmaJson.Stringify(EcmaJson.Parse(value.GetRawText()));
    private static string Number(double value) => EcmaJson.Stringify(JsonValue.Create(value));
}
