using System.Text.Json.Nodes;
using Empire.Core;
using Empire.Core.Composition;
using Empire.Core.Determinism;
using Empire.Core.Engine;
using Empire.Core.Geometry;
using Empire.Core.Lifecycle;
using Empire.Core.State;
using Empire.Core.Statuses;
using Empire.Core.Tactics;

internal static class ActorRefreshChecks
{
    private static readonly Coord Site = new(1, 1);
    private static JsonObject EndTurn() => new() { ["kind"] = "endTurn" };

    private static JsonObject Wait(int id, Coord at) => new()
    {
        ["kind"] = "command", ["unit"] = id, ["path"] = TacticalQueries.PathJson([at]),
        ["command"] = new JsonObject { ["ability"] = "wait" }
    };

    public static void Run(string oracleRoot)
    {
        var packs = EcmaJson.Parse(File.ReadAllText(Path.Combine(oracleRoot, "../../data/content-packs.json")))!.AsArray();
        var level = SiteControlChecks.Fixture();
        level["owners"] = new JsonArray(new JsonObject { ["x"] = Site.X, ["y"] = Site.Y, ["owner"] = 1 });
        NoRefreshAfterDeparture(packs.DeepClone().AsArray(), level);
        OrderedContributions(packs, level.DeepClone().AsObject());
        InitiativeRefreshesOnlyOneActor(packs, level.DeepClone().AsObject());
        CastingAndCooldown(packs.DeepClone().AsArray(), level.DeepClone().AsObject());
        InvalidContributions(packs, level);
    }

    private static void NoRefreshAfterDeparture(JsonArray packs, JsonObject level)
    {
        var poison = packs.OfType<JsonObject>().SelectMany(pack => pack["statuses"]?.AsArray().OfType<JsonObject>() ?? [])
            .Single(status => status["id"]!.GetValue<string>() == "poisoned");
        poison["periodic"]!["nonlethal"] = false;
        var engine = new BattleEngine(packs);
        var state = engine.CreateState(level);
        var actor = TacticalQueries.RequireUnit(state, 1);
        actor["hp"] = 1;
        StatusTransitions.Add(engine.Catalog, actor, "poisoned", 2, null, null);
        var battle = engine.LoadSavedBattle(engine.SaveBattle(state));
        battle.Dispatch(EndTurn());
        var events = battle.Dispatch(EndTurn()).Events;
        Require(TacticalQueries.UnitById(battle.Snapshot(), 1) is null &&
            events.Any(e => e["type"]!.GetValue<string>() == "death"), "The lethal status must remove the village occupant.");
        Require(!events.Any(e => e["type"]!.GetValue<string>() == "regen"),
            "A departed actor must not regenerate on its former site: " + string.Join(", ", events.Select(e => e["type"])));
    }

    private static EnginePlugin Contribute(ActorRefreshSystem system) => new(system.Id, 1,
        context => context.Require(BattleCapabilities.ActorRefreshSystems).Register(system),
        requiresCapabilities: [BattleCapabilities.ActorRefreshSystems]);

    private static void OrderedContributions(JsonArray packs, JsonObject level)
    {
        level["units"]![0]!["hp"] = 20;
        var add = Contribute(new("bonus.add", 400, (actor, request) => actor.Clock.Spent && actor.Recovery.SiteRate > 0
            ? request with { Healing = request.Healing + 5 } : request));
        var scale = Contribute(new("bonus.scale", 400, (_, request) => request with { Healing = request.Healing * 2 }));
        var catalog = new ReadOnlyContent(packs);
        var engine = BattleEngineFactory.Create(catalog, [scale, add]);
        var reverse = BattleEngineFactory.Create(catalog, [add, scale]);
        var vanilla = BattleEngineFactory.Create(catalog);
        var battle = engine.CreateBattle(level);
        var start = battle.Snapshot();
        var before = StateDigest.Hash(start);
        var recorder = engine.RecordBattle(start);
        Require(vanilla.Refresh.PreviewRecovery(start, 1, Site) == 20 &&
            engine.Refresh.PreviewRecovery(start, 1, Site) == 50 &&
            reverse.Refresh.PreviewRecovery(start, 1, Site) == 50,
            "A wait-site bonus must be forecast after spending the action and before scaling, not on the pre-command clock.");
        Require(engine.Refresh.PreviewRecovery(start, 1, new Coord(0, 1)) == 0 &&
            engine.Refresh.PreviewRecovery(start, 1, Site) == 50 && StateDigest.Hash(start) == before,
            "Projected stops must not move the actor, advance the phase or consume a bonus.");

        var wait = Wait(1, Site);
        var tentative = battle.Dispatch(wait);
        battle.Restore(tentative);
        Require(EcmaJson.DeepEquals(start, battle.Snapshot()) && battle.StateHash == before,
            "Undoing a stop must leave no pending recovery or plugin state.");
        battle.Dispatch(wait);
        recorder.Record(wait);
        battle.Dispatch(EndTurn());
        recorder.Record(EndTurn());
        var checkpoint = battle.Snapshot();
        var save = engine.SaveBattle(checkpoint);
        try
        {
            vanilla.LoadSavedBattle(save);
            throw new InvalidOperationException("A save requiring refresh plugins must not load without them.");
        }
        catch (StoredDocumentException error) when (error.Message.Contains("bonus.add", StringComparison.Ordinal))
        {
            // The existing ruleset manifest owns compatibility; no actor state is added to the save.
        }
        var resumed = reverse.LoadSavedBattle(save);
        var receipt = battle.Dispatch(EndTurn());
        recorder.Record(EndTurn());
        var regen = receipt.Events.Single(e => e["type"]!.GetValue<string>() == "regen");
        var after = battle.Snapshot();
        var actor = TacticalQueries.RequireUnit(after, 1);
        Require(EcmaJson.ToElement(regen["amount"]).GetDouble() == 50 &&
            EcmaJson.ToElement(actor["hp"]).GetDouble() == 70 && !actor["done"]!.GetValue<bool>(),
            "A refresh must restore the action and commit the quoted recovery exactly once.");
        Require(resumed.Dispatch(EndTurn()).StateHash == receipt.StateHash,
            "Resume must reuse the installed systems rather than the original engine.");
        var replay = reverse.ReplayBattle(level, recorder.Replay(after));
        Require(replay.DivergedAt is null && EcmaJson.DeepEquals(after, replay.State),
            "An equivalent plugin set must replay the same result regardless of install order.");
        Reject(() => battle.Restore(receipt), "An actor refresh must not reopen the previous turn's undo history.");
        var missing = new UnitHealth(catalog, TacticalQueries.RequireUnit(after, 1)).Missing;
        Require(missing is > 0 and < 50 && engine.Refresh.PreviewRecovery(after, 1, Site) == missing,
            "The query must report the actual bounded gain rather than nominal healing.");
        resumed.Dispatch(wait);
        resumed.Dispatch(EndTurn());
        var limited = resumed.Dispatch(EndTurn()).Events.Single(e => e["type"]!.GetValue<string>() == "regen");
        Require(EcmaJson.ToElement(limited["amount"]).GetDouble() == missing,
            "Only the positive bounded gain belongs to the committed event.");
    }

    private static void InitiativeRefreshesOnlyOneActor(JsonArray packs, JsonObject level)
    {
        level["rules"]!["turnOrder"] = "initiative";
        level["terrain"]![1] = ".vv..";
        level["owners"]!.AsArray().Add(new JsonObject { ["x"] = 2, ["y"] = 1, ["owner"] = 1 });
        level["units"]![0]!["hp"] = 20;
        var ally = level["units"]![0]!.DeepClone().AsObject();
        ally["key"] = "ally";
        ally["x"] = 2;
        level["units"]!.AsArray().Add(ally);
        var battle = new BattleEngine(packs).CreateBattle(level);
        for (var i = 0; i < 4; i++)
        {
            var receipt = battle.Dispatch(EndTurn());
            var state = battle.Snapshot();
            if (EcmaJson.ToElement(state["currentPlayer"]).GetInt32() != 1)
                continue;
            var active = EcmaJson.ToElement(state["turnOrder"]!["activeUnit"]).GetInt32();
            var other = active == 1 ? 3 : 1;
            var regen = receipt.Events.Single(e => e["type"]!.GetValue<string>() == "regen");
            Require(EcmaJson.ToElement(regen["unit"]).GetInt32() == active &&
                EcmaJson.ToElement(TacticalQueries.RequireUnit(state, active)["hp"]).GetDouble() == 40 &&
                EcmaJson.ToElement(TacticalQueries.RequireUnit(state, other)["hp"]).GetDouble() == 20,
                "Only the selected initiative actor can recover, not every allied village occupant.");
            return;
        }
        throw new InvalidOperationException("The allied initiative turn was never reached.");
    }

    private static void CastingAndCooldown(JsonArray packs, JsonObject level)
    {
        var meteor = packs.OfType<JsonObject>().SelectMany(pack => pack["weapons"]?.AsArray().OfType<JsonObject>() ?? [])
            .Single(weapon => weapon["id"]!.GetValue<string>() == "mage_meteor");
        meteor["castTurns"] = 3;
        level["units"]![0]!["unit"] = "mage";
        var reserve = level["units"]![1]!.DeepClone().AsObject();
        reserve["key"] = "reserve";
        reserve["x"] = 0;
        reserve["y"] = 0;
        level["units"]!.AsArray().Add(reserve);
        level["rules"]!["fog"] = false;
        var engine = new BattleEngine(packs);
        var battle = engine.CreateBattle(level);
        battle.Dispatch(new JsonObject
        {
            ["kind"] = "command", ["unit"] = 1, ["path"] = TacticalQueries.PathJson([Site]),
            ["command"] = new JsonObject
            {
                ["ability"] = "attack", ["weapon"] = "mage_meteor",
                ["target"] = TacticalQueries.CoordinateJson(new Coord(4, 1))
            }
        });
        battle.Dispatch(EndTurn());
        battle.Dispatch(EndTurn());
        var pending = battle.Snapshot();
        Require(pending["pendingCasts"]!.AsArray().Count == 1 && TacticalQueries.RequireUnit(pending, 1)["done"]!.GetValue<bool>(),
            "An unresolved cast must block action restoration across a full round.");
        var resumed = engine.LoadSavedBattle(engine.SaveBattle(pending));
        resumed.Dispatch(EndTurn());
        resumed.Dispatch(EndTurn());
        var actor = TacticalQueries.RequireUnit(resumed.Snapshot(), 1);
        Require(!actor["done"]!.GetValue<bool>() &&
            EcmaJson.ToElement(actor["weaponState"]!["mage_meteor"]!["cooldownRemaining"]).GetDouble() == 2,
            "After resolution the caster must refresh and reduce the three-turn cooldown by exactly one.");
    }

    private static void InvalidContributions(JsonArray packs, JsonObject level)
    {
        var catalog = new ReadOnlyContent(packs);
        var broken = Contribute(new("test.invalid", 500, (actor, request) => actor.UnitId == 1
            ? request with { Healing = double.NaN } : request));
        var battle = BattleEngineFactory.Create(catalog, [broken]).CreateBattle(level);
        var handoff = battle.Dispatch(EndTurn());
        var checkpoint = battle.Dispatch(Wait(2, new Coord(4, 1)));
        Reject(() => battle.Dispatch(EndTurn()), "A non-finite contribution cannot commit.");
        Require(battle.StateHash == checkpoint.StateHash, "Refusing a refresh must roll back earlier turn changes.");
        battle.Restore(checkpoint);
        Require(battle.StateHash == handoff.StateHash, "A failed handoff must leave the last valid undo intact.");

        ActorRefreshRegistry? installed = null;
        var inspect = new EnginePlugin("test.inspect", 1,
            context => installed = context.Require(BattleCapabilities.ActorRefreshSystems),
            requiresCapabilities: [BattleCapabilities.ActorRefreshSystems]);
        _ = BattleEngineFactory.Create(catalog, [inspect]);
        var entry = new ActorRefreshSystem("test.rule", 100, (_, request) => request);
        Reject(() => installed!.Register(entry), "Late rule registration must fail.");
        Reject(() => BattleEngineFactory.Create(catalog, [Contribute(entry),
            new EnginePlugin("test.duplicate", 1,
                context => context.Require(BattleCapabilities.ActorRefreshSystems).Register(entry),
                requiresCapabilities: [BattleCapabilities.ActorRefreshSystems])]), "Duplicate rules must fail before play.");
        Reject(() => BattleEngineFactory.Create(catalog, [Contribute(entry with { Priority = double.NaN })]),
            "A non-ordered priority must not enter deterministic execution.");
    }

    private static void Reject(Action run, string message)
    {
        try { run(); }
        catch (DomainInvariantException) { return; }
        throw new InvalidOperationException(message);
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
