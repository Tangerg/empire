using System.Text.Json.Nodes;
using Empire.Core;
using Empire.Core.Determinism;
using Empire.Core.Engine;
using Empire.Core.Geometry;
using Empire.Core.Statuses;
using Empire.Core.Tactics;
using Empire.Core.Transactions;

internal static class InitiativeHandoffChecks
{
    public static void Run(string oracleRoot)
    {
        var packs = EcmaJson.Parse(File.ReadAllText(Path.Combine(oracleRoot, "../../data/content-packs.json")))!.AsArray();
        foreach (var terminal in new[] { false, true })
            DelayedAttack(packs.DeepClone().AsArray(), terminal);
        ConsecutiveStatuses(packs.DeepClone().AsArray());
        AcceptedHandoffRunsAfterActionOnce(packs.DeepClone().AsArray());
        LivingCasterKeepsItsSlot(packs.DeepClone().AsArray());
    }

    private static void DelayedAttack(JsonArray packs, bool terminal)
    {
        var engine = Engine(packs, mageMove: 3, archerMove: 2, castTurns: 1);
        var level = Level(terminal ? 1 : 2);
        level["units"]![1]!["hp"] = 1;
        var battle = engine.CreateBattle(level);
        var recorder = engine.RecordBattle(battle.Snapshot());
        var attack = Meteor();
        Require(battle.Dispatch(attack).Events.Any(e => Kind(e, "castBegan")), "The legal meteor must queue.");
        recorder.Record(attack);
        var end = EndTurn();
        var before = battle.Snapshot();
        var resumed = engine.LoadSavedBattle(engine.SaveBattle(before));
        var receipt = battle.Dispatch(end);
        recorder.Record(end);
        var result = battle.Snapshot();
        Require(Dead(receipt).SequenceEqual(new[] { 2 }) && TacticalQueries.UnitById(result, 2) is null,
            "The delayed cast must resolve and remove the scheduled archer normally.");
        Require(receipt.Events.Count(e => Kind(e, "turnEnd")) == 1 && receipt.HandsOffTurn,
            "An automatic correction must not create or reopen an extra player handoff.");
        Require(resumed.Dispatch(end).StateHash == receipt.StateHash, "Resume must complete the same handoff.");
        var replay = engine.ReplayBattle(level, recorder.Replay(result));
        Require(replay.DivergedAt is null && EcmaJson.DeepEquals(result, replay.State),
            "A delayed-disposition handoff must replay exactly.");

        if (terminal)
        {
            Require(Text(result, "phase") == "over" && Started(receipt).Length == 0 &&
                receipt.Events.Count(e => Kind(e, "gameOver")) == 1 &&
                Num(result["actorTurns"]) == Num(before["actorTurns"]) + 1,
                "A terminal cast must not start the dead actor or an additional winning-team turn.");
            return;
        }

        Require(Active(result) == 3 && Started(receipt).SequenceEqual(new[] { 3 })
            && engine.Turns.Actors(result).Count == 1 && Num(result["actorTurns"]) == Num(before["actorTurns"]) + 2,
            "The dead prelude actor must not be announced; the surviving initiative actor can act without another click.");
        try
        {
            battle.Restore(receipt);
            throw new InvalidOperationException("The resumed handoff was undoable across actor turns.");
        }
        catch (DomainInvariantException) { }
    }

    private static void ConsecutiveStatuses(JsonArray packs)
    {
        Definition(packs, "statuses", "poisoned")["periodic"]!["nonlethal"] = false;
        var engine = Engine(packs, mageMove: 3, archerMove: 2, castTurns: 1);
        var level = Level(3);
        level["units"]![1]!["hp"] = 1;
        level["units"]![2]!["hp"] = 1;
        var state = engine.CreateState(level);
        foreach (var id in new[] { 2, 3 })
            StatusTransitions.Add(engine.Catalog, TacticalQueries.RequireUnit(state, id), "poisoned", 2, null, null);
        var battle = engine.LoadSavedBattle(engine.SaveBattle(state));
        var receipt = battle.Dispatch(EndTurn());
        var result = battle.Snapshot();
        Require(Dead(receipt).SequenceEqual(new[] { 2, 3 }) &&
            Started(receipt).SequenceEqual(new[] { 2, 3, 4 }) && Active(result) == 4 &&
            engine.Turns.Actors(result).Count == 1,
            "A living actor may be announced, then fall to a start status; consecutive losses must yield to the next survivor.");
        Require(receipt.Events.Count(e => Kind(e, "turnEnd")) == 1 &&
            receipt.Events.Count(e => Kind(e, "roundStart")) == 1 &&
            receipt.Events.Count(e => Kind(e, "resourceChanged") && Text(e, "resource") == "funds"
                && Num(e["subject"]!["id"]) == 2 && Num(e["amount"]) == 7) == 1 &&
            Num(TacticalQueries.Player(result, 2)["resources"]!["funds"]!["current"]) == 11,
            "Skipping absent actors must neither drop nor double resource batches for the actual round.");
    }

    private static void AcceptedHandoffRunsAfterActionOnce(JsonArray packs)
    {
        var engine = Engine(packs, mageMove: 3, archerMove: 2, castTurns: 1);
        var level = Level(2);
        level["units"]![1]!["hp"] = 1;
        var player = level["players"]![1]!.DeepClone().AsObject();
        player["id"] = 3;
        player["team"] = 3;
        level["players"]!.AsArray().Add(player);
        level["units"]![2]!["owner"] = 3;
        level["scenario"] = new JsonObject
        {
            ["variables"] = new JsonObject { ["acceptedActions"] = 0 },
            ["triggers"] = new JsonArray(new JsonObject
            {
                ["id"] = "record-action",
                ["timing"] = "afterAction",
                ["condition"] = new JsonObject { ["type"] = "turnAtLeast", ["turn"] = 1 },
                ["repeat"] = new JsonObject { ["everyRounds"] = 1 },
                ["effects"] = new JsonArray(new JsonObject { ["type"] = "addVariable", ["key"] = "acceptedActions", ["amount"] = 1 }),
            }),
        };
        var battle = engine.CreateBattle(level);
        battle.Dispatch(Meteor());
        var receipt = battle.Dispatch(EndTurn());
        var after = battle.Snapshot();
        Require(Dead(receipt).SequenceEqual(new[] { 2 }) && Active(after) == 3
            && Num(after["currentPlayer"]) == 3 && Num(after["scenario"]!["variables"]!["acceptedActions"]) == 2,
            "The same accepted end-turn must not run the after-action scenario again after reaching the next side.");
    }

    private static void LivingCasterKeepsItsSlot(JsonArray packs)
    {
        var engine = Engine(packs, mageMove: 6, archerMove: 1, castTurns: 3);
        var battle = engine.CreateBattle(Level(2));
        battle.Dispatch(Meteor());
        var receipt = battle.Dispatch(EndTurn());
        var result = battle.Snapshot();
        Require(Active(result) == 1 && Started(receipt).SequenceEqual(new[] { 1 }) &&
            result["pendingCasts"]!.AsArray().Count == 1 && engine.Turns.Actors(result).Count == 0,
            "A living but occupied caster keeps its real initiative slot; don't treat every empty command list as a departure.");
    }

    private static JsonObject Level(int opponents)
    {
        var level = SiteControlChecks.Fixture();
        level["id"] = "test.initiative-handoff";
        level["terrain"]![1] = ".....";
        level["rules"]!["turnOrder"] = "initiative";
        level["rules"]!["fog"] = false;
        level["rules"]!["baseResourceGrants"] = new JsonArray(new JsonObject { ["resource"] = "funds", ["amount"] = 7 });
        level["players"]![1]!["resources"]!["funds"]!["current"] = 4;
        var units = level["units"]!.AsArray();
        units[0]!["unit"] = "mage";
        foreach (var i in Enumerable.Range(1, opponents - 1))
        {
            var reserve = units[1]!.DeepClone().AsObject();
            reserve["key"] = $"reserve-{i}";
            reserve["x"] = i - 1;
            reserve["y"] = 0;
            units.Add(reserve);
        }
        return level;
    }

    private static BattleEngine Engine(JsonArray packs, int mageMove, int archerMove, int castTurns)
    {
        Definition(packs, "units", "mage")["movement"] = mageMove;
        Definition(packs, "units", "c01.archer")["movement"] = archerMove;
        Definition(packs, "weapons", "mage_meteor")["castTurns"] = castTurns;
        return new BattleEngine(packs);
    }

    private static JsonObject Definition(JsonArray packs, string family, string id) => packs.OfType<JsonObject>()
        .SelectMany(pack => pack[family]?.AsArray().OfType<JsonObject>() ?? []).Single(x => Text(x, "id") == id);
    private static JsonObject EndTurn() => new() { ["kind"] = "endTurn" };
    private static JsonObject Meteor() => new()
    {
        ["kind"] = "command", ["unit"] = 1, ["path"] = TacticalQueries.PathJson([new Coord(1, 1)]),
        ["command"] = new JsonObject { ["ability"] = "attack", ["weapon"] = "mage_meteor",
            ["target"] = TacticalQueries.CoordinateJson(new Coord(4, 1)) },
    };
    private static string? Text(JsonObject node, string key) => node[key]?.GetValue<string>();
    private static bool Kind(JsonObject e, string type) => Text(e, "type") == type;
    private static int Num(JsonNode? n) => EcmaJson.ToElement(n).GetInt32();
    private static int Active(JsonObject state) => Num(state["turnOrder"]!["activeUnit"]);
    private static int[] Started(BattleReceipt receipt) => receipt.Events.Where(e => Kind(e, "turnStart")).Select(e => Num(e["activeUnit"])).ToArray();
    private static int[] Dead(BattleReceipt receipt) => receipt.Events.Where(e => Kind(e, "death")).Select(e => Num(e["unit"])).ToArray();

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
