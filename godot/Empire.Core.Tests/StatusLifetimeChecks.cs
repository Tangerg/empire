using System.Text.Json.Nodes;
using Empire.Core.Composition;
using Empire.Core.Determinism;
using Empire.Core.State;
using Empire.Core.Statuses;
using Empire.Core.Tactics;
using Empire.Core.Transactions;

internal static class StatusLifetimeChecks
{
    private const string Inspired = "inspired";
    private const string Armor = "armor_down";

    public static void Run(string oracleRoot)
    {
        var packs = EcmaJson.Parse(File.ReadAllText(Path.Combine(oracleRoot, "../../data/content-packs.json")))!.AsArray();
        var catalog = new ReadOnlyContent(packs);

        var (renewed, renewal) = Tick(catalog, tick =>
        {
            StatusTransitions.Remove(tick.Unit, Inspired, tick.Emit);
            StatusTransitions.Add(tick.Content, tick.Unit, Inspired, 3, null, tick.Emit);
        });
        Require(Remaining(renewed, 1, Inspired) == 3
            && ForStatus(renewal, Inspired).SequenceEqual(new[] { "statusRemoved", "statusApplied" }),
            "An expiring instance must not shorten or remove a fresh instance of the same status.");

        var (refreshed, refresh) = Tick(catalog, tick =>
            StatusTransitions.Add(tick.Content, tick.Unit, Inspired, 3, null, tick.Emit));
        Require(Remaining(refreshed, 1, Inspired) == 2
            && ForStatus(refresh, Inspired).SequenceEqual(new[] { "statusApplied" }),
            "Refreshing the same instance must still consume its current owner-turn tick.");

        var (replacedLater, replacement) = Tick(catalog, tick =>
        {
            StatusTransitions.Remove(tick.Unit, Armor, tick.Emit);
            StatusTransitions.Add(tick.Content, tick.Unit, Armor, 3, null, tick.Emit);
        }, StaleHook);
        Require(Remaining(replacedLater, 1, Armor) == 3 && !RanStaleHook(replacement),
            "A detached later status may not execute, and its replacement starts at the next owner turn.");

        var (departed, departure) = Tick(catalog, tick =>
            new BattleRelocation(tick.State).RemoveUnit(3), StaleHook, armorOnAlly: true);
        Require(TacticalQueries.UnitById(departed, 3) is null && !RanStaleHook(departure),
            "A unit removed by an earlier scheduled actor cannot run its own stale status hook.");
    }

    private static (JsonObject State, BattleReceipt Receipt) Tick(ReadOnlyContent catalog,
        Action<StatusLifecycleContext> onInspired, Action<StatusLifecycleContext>? onArmor = null,
        bool armorOnAlly = false)
    {
        var plugin = new EnginePlugin("status.test.lifetime", 1, context =>
        {
            var registry = context.Require(BattleCapabilities.StatusBehaviors);
            registry.Register(new(Inspired, onInspired));
            if (onArmor is not null)
                registry.Register(new(Armor, onArmor));
        }, requiresCapabilities: [BattleCapabilities.StatusBehaviors]);
        var engine = BattleEngineFactory.Create(catalog, [plugin]);
        var level = SiteControlChecks.Fixture();
        level["id"] = "test.owner-turn-status-lifetime";
        if (armorOnAlly)
        {
            var ally = level["units"]![0]!.DeepClone().AsObject();
            ally["key"] = "ally";
            ally["x"] = 2;
            level["units"]!.AsArray().Add(ally);
        }

        var state = engine.CreateState(level);
        StatusTransitions.Add(catalog, TacticalQueries.RequireUnit(state, 1), Inspired, 1, null, null);
        if (onArmor is not null)
            StatusTransitions.Add(catalog, TacticalQueries.RequireUnit(state, armorOnAlly ? 3 : 1), Armor, 1, null, null);
        var battle = engine.LoadSavedBattle(engine.SaveBattle(state));
        var endTurn = new JsonObject { ["kind"] = "endTurn" };
        battle.Dispatch(endTurn);
        var resumed = engine.LoadSavedBattle(engine.SaveBattle(battle.Snapshot()));
        var receipt = battle.Dispatch(endTurn);
        var loaded = resumed.Dispatch(endTurn);
        Require(receipt.StateHash == loaded.StateHash && receipt.Events.Count == loaded.Events.Count &&
            receipt.Events.Zip(loaded.Events).All(pair => EcmaJson.DeepEquals(pair.First, pair.Second)),
            "The saved turn must restore exactly the same status membership and tick decisions.");
        return (battle.Snapshot(), receipt);
    }

    private static double? Remaining(JsonObject state, int id, string status)
    {
        var current = TacticalQueries.RequireUnit(state, id)["statuses"]!.AsArray().OfType<JsonObject>()
            .SingleOrDefault(x => x["id"]!.GetValue<string>() == status);
        return current is null ? null : EcmaJson.ToElement(current["remaining"]).GetDouble();
    }

    private static IEnumerable<string> ForStatus(BattleReceipt receipt, string status) => receipt.Events
        .Where(e => e["status"]?.GetValue<string>() == status).Select(e => e["type"]!.GetValue<string>());

    private static void StaleHook(StatusLifecycleContext tick) =>
        tick.Emit(new JsonObject { ["type"] = "scenarioSignal", ["signal"] = "stale-status-hook" });

    private static bool RanStaleHook(BattleReceipt receipt) =>
        receipt.Events.Any(e => e["signal"]?.GetValue<string>() == "stale-status-hook");

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
