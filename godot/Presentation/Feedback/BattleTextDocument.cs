using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Empire.Core.Determinism;
using Empire.Core.Objectives;
using Empire.Core.Scenario;
using Empire.Localization;

namespace Empire.Presentation.Feedback;

public sealed record BattleTextDefinitions(JsonArray Levels, ObjectiveHandlerRegistry Objectives,
    ScenarioEffectHandlerRegistry ScenarioEffects);

/// <summary>Validated presentation metadata addressed only by canonical battle identities.</summary>
public sealed partial class BattleTextDocument
{
    private sealed record TextEntry(string? Key, string? Literal, bool Generated = false)
    {
        public string? Resolve(GameText text) => Key is { } key ? text.Format(key) : Literal;
    }

    private sealed record ObjectiveEntry(TextEntry Description, TextEntry? Failure, bool LocateVisibleUnits);

    private sealed record PlayerEntry(TextEntry Name, IReadOnlyDictionary<string, ObjectiveEntry> Objectives);

    private sealed record LevelEntry(TextEntry Title, TextEntry Description,
        IReadOnlyDictionary<string, TextEntry> Signals, IReadOnlyDictionary<int, PlayerEntry> Players,
        FrozenSet<string> UnitKeys, FrozenDictionary<string, string> Actors, IReadOnlyList<ScenarioHintEntry> ScenarioHints);

    private readonly IReadOnlyDictionary<string, LevelEntry> levels;
    private readonly ObjectiveHandlerRegistry handlers;

    private BattleTextDocument(IReadOnlyDictionary<string, LevelEntry> levels,
        ObjectiveHandlerRegistry handlers)
    {
        this.levels = levels;
        this.handlers = handlers.Clone().Seal();
    }

    public static BattleTextDocument Parse(BattleTextDefinitions definitions, string json)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(json);
        var levels = definitions.Levels;
        var handlers = definitions.Objectives;
        var effects = definitions.ScenarioEffects;
        ArgumentNullException.ThrowIfNull(levels);
        ArgumentNullException.ThrowIfNull(handlers);
        ArgumentNullException.ThrowIfNull(effects);
        var root = Fields(EcmaJson.Parse(json, rejectDuplicateProperties: true), "battle text document", "schema", "levels");
        if (Integer(root["schema"], "battle text metadata schema") != 4)
            throw new LocalizationException("Unsupported battle text metadata schema.");
        var declaredLevels = Properties(root["levels"], "battle text levels");
        var canonicalLevels = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var raw in levels)
        {
            var level = Object(raw, "level");
            var id = RequiredString(level["id"], "level id");
            if (!canonicalLevels.TryAdd(id, level))
                throw new LocalizationException($"Duplicate canonical level identity '{id}'.");
        }
        RequireSameKeys(canonicalLevels.Keys, declaredLevels.Keys, "levels");

        var result = new Dictionary<string, LevelEntry>(StringComparer.Ordinal);
        foreach (var (levelId, level) in canonicalLevels)
        {
            var declaredLevel = Properties(declaredLevels[levelId], $"level '{levelId}'");
            var hasHints = declaredLevel.Remove("scenarioHints", out var rawHints);
            RequireSameKeys(new[] { "title", "description", "signals", "players", "actors" }, declaredLevel.Keys, $"level '{levelId}'");
            var hints = hasHints ? ParseScenarioHints(rawHints, level) : System.Array.Empty<ScenarioHintEntry>();
            var title = Entry(declaredLevel["title"], $"level title '{levelId}'", allowGenerated: false);
            var description = Entry(declaredLevel["description"], $"level description '{levelId}'", allowGenerated: false);
            var declaredSignals = Properties(declaredLevel["signals"], $"signals for '{levelId}'");
            var signalIds = new HashSet<string>(StringComparer.Ordinal);
            if (level["scenario"]?["triggers"] is { } triggers)
                foreach (var trigger in Array(triggers, $"triggers for '{levelId}'"))
                    foreach (var effect in Array(Object(trigger, "trigger")["effects"], "trigger effects"))
                        signalIds.UnionWith(effects.Signals(Object(effect, "scenario effect")));
            RequireSameKeys(signalIds, declaredSignals.Keys, $"signals for '{levelId}'");
            var signals = declaredSignals.ToDictionary(pair => pair.Key,
                pair => Entry(pair.Value, $"signal '{levelId}/{pair.Key}'", allowGenerated: false), StringComparer.Ordinal);
            var declaredPlayers = Properties(declaredLevel["players"], $"players for '{levelId}'");
            var canonicalPlayers = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
            foreach (var raw in Array(level["players"], $"players for '{levelId}'"))
            {
                var player = Object(raw, "player");
                var playerId = Integer(player["id"], "player id").ToString(CultureInfo.InvariantCulture);
                if (!canonicalPlayers.TryAdd(playerId, player))
                    throw new LocalizationException($"Duplicate player identity '{levelId}/{playerId}'.");
            }
            RequireSameKeys(canonicalPlayers.Keys, declaredPlayers.Keys, $"players for '{levelId}'");
            var playerEntries = new Dictionary<int, PlayerEntry>();
            foreach (var (playerId, player) in canonicalPlayers)
            {
                var path = $"{levelId}/{playerId}";
                var declaredPlayer = Fields(declaredPlayers[playerId], path, "name", "objectives");
                var name = Entry(declaredPlayer["name"], $"player name '{path}'", allowGenerated: false);
                var declaredObjectives = Properties(declaredPlayer["objectives"], $"objectives for '{path}'");
                var objectiveIds = new HashSet<string>(StringComparer.Ordinal);
                var criticalIds = new HashSet<string>(StringComparer.Ordinal);
                var authored = player["objectives"] is { } rawObjectives ? Array(rawObjectives, $"objectives for '{path}'") : null;
                var effective = authored is { Count: > 0 } ? authored : Array(level["victory"], $"victory for '{levelId}'");
                foreach (var raw in effective)
                    Visit(Object(raw, "objective"));
                RequireSameKeys(objectiveIds, declaredObjectives.Keys, $"objectives for '{path}'");
                var descriptions = declaredObjectives.ToDictionary(pair => pair.Key,
                    pair => Objective(pair.Value, $"objective '{path}/{pair.Key}'", criticalIds.Contains(pair.Key)), StringComparer.Ordinal);
                playerEntries.Add(int.Parse(playerId, CultureInfo.InvariantCulture), new(name, descriptions));

                void Visit(JsonObject objective)
                {
                    var id = RequiredString(objective["id"], $"objective id for '{path}'");
                    if (!objectiveIds.Add(id))
                        throw new LocalizationException($"Duplicate objective identity '{path}/{id}'.");
                    var kind = RequiredString(objective["type"], $"objective kind for '{path}/{id}'");
                    if (!handlers.Has(kind))
                        throw new LocalizationException($"Unknown objective kind '{kind}' for '{path}/{id}'.");
                    if (handlers.Role(objective) == "critical")
                        criticalIds.Add(id);
                    foreach (var child in handlers.Children(objective))
                        Visit(child);
                }
            }
            var unitKeys = Array(level["units"], $"units for '{levelId}'").OfType<JsonObject>()
                .Where(unit => unit["key"] is not null).Select(unit => RequiredString(unit["key"], "unit key"))
                .ToFrozenSet(StringComparer.Ordinal);
            var actors = Properties(declaredLevel["actors"], $"actors for '{levelId}'").ToFrozenDictionary(
                pair => pair.Key, pair => RequiredString(pair.Value, $"actor identity '{levelId}/{pair.Key}'"), StringComparer.Ordinal);
            foreach (var key in actors.Keys)
                if (!unitKeys.Contains(key))
                    throw new LocalizationException($"Actor binding references unknown unit key '{levelId}/{key}'.");
            result.Add(levelId, new(title, description, signals, playerEntries, unitKeys, actors, hints));
        }
        return new BattleTextDocument(result, handlers);
    }

    internal IReadOnlyDictionary<string, string> UnitIdentities(string levelId, JsonArray rosterBindings)
    {
        var level = Level(levelId);
        var identities = new Dictionary<string, string>(level.Actors, StringComparer.Ordinal);
        foreach (var raw in rosterBindings)
        {
            var binding = Fields(raw, "roster identity binding", "campaignUnit", "levelUnitKey");
            var key = RequiredString(binding["levelUnitKey"], "roster unit key");
            var identity = RequiredString(binding["campaignUnit"], "campaign identity");
            if (!level.UnitKeys.Contains(key))
                throw new LocalizationException($"Roster binding references unknown unit key '{levelId}/{key}'.");
            if (!identities.TryAdd(key, identity))
                throw new LocalizationException($"Competing identity bindings for unit '{levelId}/{key}'.");
        }
        return identities.ToFrozenDictionary(StringComparer.Ordinal);
    }

    internal IReadOnlyList<string> ObjectiveKinds => handlers.Keys();

    internal void ValidateKeys(GameText text)
    {
        var entries = levels.Values.SelectMany(level => level.Players.Values
            .SelectMany(player => player.Objectives.Values
                .SelectMany(objective => objective.Failure is { } failure
                    ? new[] { objective.Description, failure } : new[] { objective.Description }).Prepend(player.Name))
            .Concat(level.Signals.Values)
            .Concat(level.ScenarioHints.SelectMany(hint => new[] { hint.Title, hint.Instruction, hint.Completed, hint.WaitLabel, hint.ArrivalInstruction,
                hint.ArrivalWithObservedActor?.Present, hint.ArrivalWithObservedActor?.Departed }.OfType<TextEntry>()))
            .Append(level.Title).Append(level.Description)).ToArray();
        text.ValidateKeys(entries.Where(entry => entry.Key is not null).Select(entry => entry.Key!));
        foreach (var entry in entries.Where(entry => !entry.Generated))
            _ = entry.Resolve(text);
    }

    internal string LevelTitle(GameText text, string levelId) => Level(levelId).Title.Resolve(text)!;
    internal string LevelDescription(GameText text, string levelId) => Level(levelId).Description.Resolve(text)!;
    internal string SignalName(GameText text, string levelId, string signalId) =>
        Level(levelId).Signals.TryGetValue(signalId, out var entry) ? entry.Resolve(text)!
            : throw new LocalizationException($"Missing signal presentation '{levelId}/{signalId}'.");

    internal string PlayerName(GameText text, string levelId, int playerId) => Player(levelId, playerId).Name.Resolve(text)!;

    internal string? ObjectiveDescription(GameText text, string levelId, int playerId, string objectiveId)
    {
        var player = Player(levelId, playerId);
        return player.Objectives.TryGetValue(objectiveId, out var entry) ? entry.Description.Resolve(text)
            : throw new LocalizationException($"Missing objective presentation '{levelId}/{playerId}/{objectiveId}'.");
    }

    internal string? ObjectiveFailureDescription(GameText text, string levelId, int playerId, string objectiveId)
    {
        var player = Player(levelId, playerId);
        return player.Objectives.TryGetValue(objectiveId, out var entry) ? entry.Failure?.Resolve(text)
            : throw new LocalizationException($"Missing objective presentation '{levelId}/{playerId}/{objectiveId}'.");
    }

    internal bool LocatesVisibleObjectiveUnits(string levelId, int playerId, string objectiveId) =>
        Player(levelId, playerId).Objectives.TryGetValue(objectiveId, out var entry) && entry.LocateVisibleUnits;

    internal IReadOnlyList<JsonElement> Children(JsonElement definition) => handlers.Children(Object(EcmaJson.Parse(definition.GetRawText()), "objective"))
        .Select(EcmaJson.ToElement).ToArray();

    private LevelEntry Level(string levelId) => levels.TryGetValue(levelId, out var level) ? level
        : throw new LocalizationException($"Missing level presentation '{levelId}'.");

    private PlayerEntry Player(string levelId, int playerId)
    {
        return Level(levelId).Players.TryGetValue(playerId, out var player) ? player
            : throw new LocalizationException($"Missing player presentation '{levelId}/{playerId}'.");
    }

    private static ObjectiveEntry Objective(JsonNode? value, string path, bool critical)
    {
        var fields = Properties(value, path);
        var hasFailure = fields.Remove("failure", out var failure);
        if (hasFailure != critical)
            throw new LocalizationException(critical
                ? $"{path} requires a failure description for its critical objective."
                : $"{path} must not declare a failure description for a noncritical objective.");
        var locate = false;
        if (fields.Remove("locateVisibleUnits", out var option)
            && (option is not JsonValue flag || !flag.TryGetValue(out locate)))
            throw new LocalizationException($"{path} requires a boolean 'locateVisibleUnits'.");
        var description = new JsonObject(fields.Select(pair =>
            new KeyValuePair<string, JsonNode?>(pair.Key, pair.Value?.DeepClone())));
        return new(Entry(description, path, allowGenerated: true),
            critical ? Entry(failure, $"failure description for {path}", allowGenerated: false) : null, locate);
    }

    private static TextEntry Entry(JsonNode? value, string path, bool allowGenerated)
    {
        var fields = Properties(value, path);
        if (allowGenerated && fields.Count == 1 && fields.TryGetValue("generated", out var generated) &&
            generated is JsonValue scalar && scalar.TryGetValue<bool>(out var flag) && flag)
            return new(null, null, Generated: true);
        if (fields.Count != 1 || (!fields.ContainsKey("key") && !fields.ContainsKey("literal")))
            throw new LocalizationException(allowGenerated
                ? $"{path} must contain exactly one 'key', 'literal', or 'generated: true' field."
                : $"{path} must contain exactly one 'key' or 'literal' field.");
        var (field, raw) = fields.Single();
        var text = RequiredString(raw, path);
        return field == "key" ? new(text, null) : new(null, text);
    }

    private static Dictionary<string, JsonNode?> Fields(JsonNode? value, string path, params string[] expected)
    {
        var fields = Properties(value, path);
        RequireSameKeys(expected, fields.Keys, path);
        return fields;
    }

    private static Dictionary<string, JsonNode?> Properties(JsonNode? value, string path)
    {
        var result = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var (key, property) in Object(value, path))
        {
            if (string.IsNullOrWhiteSpace(key))
                throw new LocalizationException($"{path} contains an empty identity.");
            if (!result.TryAdd(key, property))
                throw new LocalizationException($"Duplicate field or identity '{key}' in {path}.");
        }
        return result;
    }

    private static void RequireSameKeys(IEnumerable<string> expected, IEnumerable<string> actual, string path)
    {
        var required = expected.ToHashSet(StringComparer.Ordinal);
        var declared = actual.ToHashSet(StringComparer.Ordinal);
        var missing = required.Except(declared).ToArray();
        var unknown = declared.Except(required).ToArray();
        if (missing.Length != 0 || unknown.Length != 0)
            throw new LocalizationException($"Invalid {path}: missing [{string.Join(", ", missing)}]; unknown [{string.Join(", ", unknown)}].");
    }

    private static string RequiredString(JsonElement value, string path)
    {
        if (value.ValueKind != JsonValueKind.String)
            throw new LocalizationException($"{path} must be a nonempty string.");
        var text = EcmaJson.ReadString(EcmaJson.Parse(value.GetRawText()));
        if (string.IsNullOrWhiteSpace(text))
            throw new LocalizationException($"{path} must be a nonempty string.");
        return text;
    }

    private static string RequiredString(JsonNode? value, string path) => value is null
        ? throw new LocalizationException($"Missing {path}.") : RequiredString(EcmaJson.ToElement(value), path);

    private static int Integer(JsonNode? value, string path)
    {
        if (value is null)
            throw new LocalizationException($"Missing {path}.");
        var element = EcmaJson.ToElement(value);
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var result))
            throw new LocalizationException($"{path} must be an integer.");
        return result;
    }

    private static JsonObject Object(JsonNode? value, string path) => value as JsonObject
        ?? throw new LocalizationException($"{path} must be an object.");

    private static JsonArray Array(JsonNode? value, string path) => value as JsonArray
        ?? throw new LocalizationException($"{path} must be an array.");
}
