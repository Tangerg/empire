using System.Text.Json.Nodes;
using Empire.Core;
using Empire.Core.Campaign;
using Empire.Core.Engine;
using Empire.Core.Combat;
using Empire.Core.Determinism;
using Empire.Core.Lifecycle;
using Empire.Core.Tactics;
using Empire.Presentation.Feedback;

namespace Empire.Application;

public sealed record CampaignApplicationRules(BattleEngine Engine, SessionPresentationText Presentation);
internal sealed record CompletionReasonRules(VictorySystem Objectives, BattleText Text);

/// <summary>Owns the campaign/battle lifecycle; request facts are derived from the canonical campaign.</summary>
public sealed class GrayFlagCampaign
{
    private readonly JsonObject definition;
    private readonly BattleEngine engine;
    private readonly SessionPresentationText presentation;
    private readonly CampaignBattleBridge bridge;
    private readonly CampaignRules campaignRules = CampaignRules.Create();
    private readonly IReadOnlyDictionary<string, JsonObject> levels;
    private CampaignRuntime runtime;
    private PendingBattle? pending;
    private sealed record PendingBattle(JsonObject Request, GrayFlagSession Session, bool AtCamp, string SourceIdentity);

    public bool AtCamp => pending?.AtCamp == true;
    public bool HasPendingBattle => pending is not null;
    public GrayFlagSession? Battle => pending?.Session;
    public JsonObject Snapshot() => runtime.Snapshot();
    public JsonObject Node() => runtime.Node();
    public JsonArray Choices() => runtime.Choices();
    public JsonObject? RequestSnapshot() => pending?.Request.DeepClone() as JsonObject;
    public JsonObject BattleLevel() => (JsonObject)(pending?.Request["level"] ?? levels[Node()["level"]!.GetValue<string>()]).DeepClone();
    public void Advance() => runtime.Advance();
    public void Choose(string id) => runtime.Choose(id);

    public GrayFlagCampaign(CampaignApplicationRules rules, JsonObject definition, JsonArray levels, JsonObject? initialState = null)
    {
        var engine = rules.Engine;
        var presentation = rules.Presentation;
        this.definition = EcmaJson.Normalize(definition)!.AsObject();
        this.engine = engine;
        this.presentation = presentation;
        this.levels = levels.OfType<JsonObject>().ToDictionary(level => level["id"]!.GetValue<string>(),
            level => (JsonObject)level.DeepClone(), StringComparer.Ordinal);
        bridge = new CampaignBattleBridge(new CampaignBattleBridgeRules(id => this.levels.TryGetValue(id, out var level) ? (JsonObject)level.DeepClone()
            : throw new CampaignInvariantException($"Unknown campaign level {id}"), engine.Catalog, Empire.Core.Engine.LevelNormalizer.Normalize, GrayFlagCampaignPolicy.MarkerDispositions));
        CampaignSaveAdmission.ValidateDefinition(engine.UnitContentIssues, this.definition);
        runtime = new CampaignRuntime(campaignRules, this.definition, initialState);
        if (initialState is not null)
            CampaignSaveAdmission.ValidateRuntimeState(engine.UnitContentIssues, runtime.Snapshot());
        if (runtime.Snapshot()["pendingBattle"] is not null)
            throw new CampaignActionException("A campaign-only resume cannot reconstruct a pending battle. Load the complete application save instead.");
    }

    public IReadOnlyDictionary<string, double> OpeningRosterHealth()
    {
        var request = pending?.Request ?? PrepareBattle().Request;
        var opening = engine.CreateState(request["level"]!.AsObject());
        var units = opening["units"]!.AsArray().OfType<JsonObject>().ToDictionary(unit => unit["key"]!.GetValue<string>(), StringComparer.Ordinal);
        var health = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var binding in request["rosterBindings"]!.AsArray().OfType<JsonObject>())
        {
            var unit = units[binding["levelUnitKey"]!.GetValue<string>()];
            var maximum = engine.Catalog.Definition("units", unit["type"]!.GetValue<string>())!.Value.GetProperty("maxHp").GetDouble();
            health.Add(binding["campaignUnit"]!.GetValue<string>(), unit["hp"]!.GetValue<double>() / maximum);
        }
        return new System.Collections.ObjectModel.ReadOnlyDictionary<string, double>(health);
    }

    private (CampaignRuntime Runtime, JsonObject Request) PrepareBattle()
    {
        var nextRuntime = new CampaignRuntime(campaignRules, definition, runtime.Snapshot());
        var request = GrayFlagCampaignPolicy.ApplyBattleContext(nextRuntime.BeginBattle(bridge), nextRuntime.Snapshot());
        return (nextRuntime, request);
    }

    public void BeginBattle()
    {
        if (pending is not null)
        {
            if (!AtCamp)
                throw new CampaignActionException("A battle is already open.");
            RestartBattle();
            return;
        }
        var (nextRuntime, request) = PrepareBattle();
        var next = new PendingBattle(request, new GrayFlagSession(new(engine, presentation, request["rosterBindings"]!.AsArray()), request["level"]!.AsObject()), false, EcmaJson.Sha256(request["level"]));
        runtime = nextRuntime;
        pending = next;
    }

    public (string Outcome, CampaignBattleSummary Summary, string CompletionReason) BattleSummary()
    {
        var current = RequireConcludedBattle();
        var state = current.Session.Snapshot();
        var events = current.Session.Events;
        var result = bridge.Result(current.Request, state, events);
        var level = current.Request["level"]!.AsObject();
        var chapter = level["extra"]?["chapter"]?.GetValue<int>() ?? 1;
        if (chapter == 0)
            chapter = 1;
        var perspective = current.Request["perspectivePlayer"]!.GetValue<int>();
        var summary = CampaignBattleSummary.Create(
            new CampaignSummaryText(presentation.Messages, presentation.Battle, current.Session.UnitName),
            chapter, perspective, EcmaJson.ToElement(state),
            result["signals"]!.AsArray().Select(signal => signal!.GetValue<string>()), BattleEventFacts.StrikeCount(events));
        var reason = ProjectCompletionReason(new(engine.Victory, presentation.Battle), state, perspective, summary.Outcome);
        return (result["outcome"]!.GetValue<string>(), summary, reason);
    }

    internal static string ProjectCompletionReason(CompletionReasonRules rules, JsonObject final, int perspective, string genericReason)
    {
        if (BattleConclusion.FromState(final)?.Team is not { } winner || winner == TacticalQueries.TeamOf(final, perspective))
            return genericReason;

        var levelId = final["levelId"]!.GetValue<string>();
        var reasons = rules.Objectives.Objectives(final, perspective)
            // A child's loss can propagate through a wrapper without triggering its own guard.
            .Where(objective => objective is { Role: "critical", Status: "failed" }
                && objective.Children.All(child => child.Status != "failed"))
            .Select(objective => rules.Text.ObjectiveFailureDescription(levelId, perspective, objective))
            .OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        return reasons is [var known] ? known : genericReason;
    }

    public void FinishBattle()
    {
        var current = RequireConcludedBattle();
        var result = bridge.Result(current.Request, current.Session.Snapshot(), current.Session.Events);
        runtime.CompleteBattle(GrayFlagCampaignPolicy.ApplyBattleResult(result, runtime.Snapshot()));
        pending = null;
    }

    public void ExitBattle() => ResetBattle(atCamp: true);
    public void RestartBattle() => ResetBattle(atCamp: false);

    private void ResetBattle(bool atCamp)
    {
        var current = pending ?? throw new CampaignActionException("No battle to restart.");
        pending = new(current.Request, new GrayFlagSession(new(engine, presentation, current.Request["rosterBindings"]!.AsArray()), current.Request["level"]!.AsObject()), atCamp, current.SourceIdentity);
    }

    private PendingBattle RequireConcludedBattle()
    {
        if (pending is not { AtCamp: false } current || current.Session.Snapshot()["phase"]!.GetValue<string>() != "over")
            throw new CampaignActionException("The battle has not concluded.");
        return current;
    }

    public JsonObject Save() => new()
    {
        ["schema"] = ApplicationSaveDocument.Schema,
        ["campaign"] = CampaignSave.Create(definition, runtime.Snapshot()),
        ["mode"] = pending is null ? "campaign" : AtCamp ? "camp" : "battle",
        ["battle"] = pending is { AtCamp: false } ? pending.Session.Save() : null,
        ["battleSourceSha256"] = pending?.SourceIdentity,
        ["events"] = pending is { AtCamp: false }
            ? new JsonArray(pending.Session.Events.Select(value => (JsonNode)value.DeepClone()).ToArray()) : new JsonArray(),
    };

    public void Load(JsonNode? document)
    {
        var saved = ApplicationSaveDocument.Read(engine.UnitContentIssues, definition, document);
        var nextRuntime = new CampaignRuntime(campaignRules, definition, saved.CampaignState);
        PendingBattle? next = null;
        if (saved.Location != CampaignLocation.Campaign)
        {
            JsonObject request;
            try
            {
                request = nextRuntime.PendingBattleRequest(bridge);
            }
            catch (PendingBattleIdentityException error)
            {
                throw new StoredDocumentException("Saved pending battle identity is invalid.", error);
            }
            request = GrayFlagCampaignPolicy.ApplyBattleContext(request, nextRuntime.Snapshot());
            var sourceIdentity = EcmaJson.Sha256(request["level"]);
            if (saved.BattleSourceSha256 != sourceIdentity)
                throw new StoredDocumentException("Saved battle does not match the campaign level.");
            ValidateSavedSignals(request["level"]!.AsObject(), saved.Events);
            var opening = new GrayFlagSession(new(engine, presentation, request["rosterBindings"]!.AsArray()), request["level"]!.AsObject());
            var session = saved.Location == CampaignLocation.Camp
                ? opening
                : GrayFlagSession.FromSave(new(engine, presentation, request["rosterBindings"]!.AsArray()), saved.Battle!, saved.Events);
            var state = session.Snapshot();
            if (state["levelId"]?.GetValue<string>() != request["levelId"]!.GetValue<string>() ||
                !EcmaJson.DeepEquals(state["map"]?["width"], request["level"]!["width"]) ||
                !EcmaJson.DeepEquals(state["map"]?["height"], request["level"]!["height"]))
                throw new StoredDocumentException("Saved battle does not match the campaign level.");
            next = new(request, session, saved.Location == CampaignLocation.Camp, sourceIdentity);
        }
        runtime = nextRuntime;
        pending = next;
    }

    private void ValidateSavedSignals(JsonObject level, JsonArray events)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);
        if (level["scenario"]?["triggers"] is JsonArray triggers)
            foreach (var trigger in triggers.OfType<JsonObject>())
                foreach (var effect in trigger["effects"]!.AsArray().OfType<JsonObject>())
                    declared.UnionWith(engine.ScenarioEffects.Signals(effect));
        foreach (var entry in events.OfType<JsonObject>())
            if (entry["type"]!.GetValue<string>() == "scenarioSignal" && !declared.Contains(entry["signal"]!.GetValue<string>()))
                throw new StoredDocumentException("Saved scenario signal is not declared by the campaign level.");
    }

}
