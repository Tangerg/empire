using System.Text.Json.Nodes;
using Empire.Application;
using Empire.Core.Determinism;
using Empire.Core.Engine;
using Empire.Core.Geometry;
using Empire.Core.Tactics;
using Empire.Presentation.Tactical;
using Empire.Presentation.Feedback;
using Empire.Localization;
using Godot;

namespace Empire.Presentation;
/// <summary>Detached objective negatives and authored campaign routes test different boundaries.</summary>
public partial class C01MissionChecks : Node
{
    public override void _Ready()
    {
        try
        {
            var engine = new BattleEngine(PresentationJson.Load<JsonArray>("res://data/content-packs.json"));
            Run(engine, BattleTextChecks.OpeningLevel());
            CheckCampaignRoutes(engine);
            GetTree().Quit(0);
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
    // The capture harness resumes the same verified, settled campaign through
    // the public menu. It never edits history or injects a made-up story response.
    internal static void CheckCampaignRoutes(BattleEngine engine, Action<JsonObject, JsonObject>? witnessSlot = null,
        bool reliefWitness = true, bool beforeGate = false)
    {
        var text = GodotTextCatalog.LoadSimplifiedChinese();
        var presentation = BattleTextChecks.Session(engine, text);
        var levels = PresentationJson.Load<JsonArray>("res://data/grayflag-campaign-levels.json");
        var definition = PresentationJson.Load<JsonObject>("res://data/grayflag-campaign.json");
        var rules = new CampaignApplicationRules(engine, presentation);
        var story = StoryDocument.Load(text);
        var aftermath = story.Stories.Single(s => s.Id == "c01/aftermath-01");
        var portraits = PortraitCatalogResources.Load();
        var art = NarrativePresentationDocument.Load(text, portraits);
        foreach (var (file, relief) in new[] { ("c01-steady-victory", false), ("c01-north-relief-victory", true) })
        {
            if (witnessSlot is not null && relief != reliefWitness) continue;
            var route = PresentationJson.Load<JsonObject>($"res://tests/native/{file}.json");
            var choice = route["choice"]!.GetValue<string>();
            var campaign = new GrayFlagCampaign(rules, definition, levels);
            ReachOpening(campaign, choice, route["levelId"]!.GetValue<string>());
            campaign.BeginBattle();
            Check(StateDigest.Hash(campaign.Battle!.Snapshot()) == route["initialStateHash"]!.GetValue<string>(),
                "The recorded deployment must belong to the current mill battlefield.");
            var openingHealth = campaign.OpeningRosterHealth();
            var actions = route["actions"]!.AsArray();
            var reliefOrders = 0;
            var bridgeDeck = new HashSet<Coord>();
            var dike = new HashSet<Coord>();
            for (var i = 0; i < actions.Count; ++i)
            {
                var battle = campaign.Battle!;
                var command = actions[i]!.AsObject();
                Check(!battle.IsConcluded, $"Route {file} ended before order {i}.");
                if (battle.IsComputerTurn)
                {
                    Check(EcmaJson.DeepEquals(engine.Ai.ChooseAction(battle.Snapshot()), command)
                        && battle.AdvanceComputerStep() is { Committed: true }, $"Live opponent diverged at {file} order {i}.");
                }
                else
                {
                    var path = command["path"] is JsonArray movement
                        ? movement.OfType<JsonObject>().Select(TacticalQueries.Position).ToArray() : [];
                    var gateOrder = path.Length > 0 && path[^1] == new Coord(20, 9);
                    var throughMill = path.Any(cell => cell == new Coord(20, 10));
                    if (beforeGate && gateOrder)
                    {
                        witnessSlot?.Invoke(definition, campaign.Save());
                        return;
                    }
                    if (path.Length > 0 && command["unit"]!.GetValue<int>() == 2)
                    {
                        foreach (var tile in path.Where(cell => cell.Y == 12 && cell.X is 13 or 14)) bridgeDeck.Add(tile);
                        foreach (var tile in path.Where(cell => cell.Y == 3 && cell.X is >= 14 and <= 21)) dike.Add(tile);
                    }
                    var before = gateOrder ? battle.Snapshot() : null;
                    if (throughMill) Check(relief && reliefOrders > 0, "The closed mill passage is not a movement stop.");
                    var accepted = battle.Dispatch(EcmaJson.ToElement(command), battle.Revision);
                    Check(accepted.Accepted, $"Recorded {file} order {i} refused: {accepted.Message}");
                    if (before is not null)
                    {
                        ++reliefOrders;
                        var after = battle.Snapshot();
                        Check(MillPassage(before) == "wall" && MillPassage(after) == "road",
                            "Cranking the gate must replace the actual blocking cell with a walkable road.");
                        Check(after["markers"]!.AsArray().OfType<JsonObject>().Any(marker =>
                            marker["kind"]?.GetValue<string>() == "surrendered"
                            && marker["fallenUnit"]?["key"]?.GetValue<string>() == "vanguard-archer"),
                            "The living guard must escort the workers out without being counted as a death.");
                        Check(battle.GetTacticalQueries(1).InteractiveCells.Contains(new BoardCell(20, 10)),
                            "The open rear route remains a canonical board cell.");
                        Check(battle.Undo(battle.Revision).Accepted && EcmaJson.DeepEquals(before, battle.Snapshot()),
                            "Undo must restore wall, guard and one-shot trigger state together.");
                        Check(battle.Dispatch(EcmaJson.ToElement(command), battle.Revision).Accepted
                            && EcmaJson.DeepEquals(after, battle.Snapshot()), "The same order after undo must reproduce the same release.");
                    }
                }
                if (i == actions.Count / 2)
                {
                    var restored = new GrayFlagCampaign(rules, definition, levels);
                    restored.Load(campaign.Save());
                    Check(EcmaJson.DeepEquals(battle.Snapshot(), restored.Battle!.Snapshot()), "Midpoint manual save must reproduce the exact battle.");
                    campaign = restored;
                }
            }
            var state = campaign.Battle!.Snapshot();
            Check(StateDigest.Hash(state) == route["finalStateHash"]!.GetValue<string>()
                && state["conclusion"]?["objective"]?.GetValue<string>() == "primary"
                && campaign.BattleSummary().Outcome == "victory", "The mill operation must actually complete the victory objective.");
            Check(relief ? dike.Count == 8 && bridgeDeck.Count == 0 && reliefOrders == 1 && MillPassage(state) == "road"
                : bridgeDeck.Count == 2 && dike.Count == 0 && reliefOrders == 0 && MillPassage(state) == "wall",
                "The bridge and dry dike must be distinct real paths, not cosmetic labels on a shared trace.");
            campaign.FinishBattle();
            var result = CampaignRosterResult.Create(text, presentation.IdentityNameKeys, openingHealth, EcmaJson.ToElement(campaign.Snapshot()));
            Check(result.Rows.Select(row => row.Id).SequenceEqual(new[] { "laiya", "torren", "elin" }),
                "Result carries the deployed party, not extras from the board.");
            Check(campaign.Node()["id"]!.GetValue<string>() == "aftermath-01", "The result must enter the next narrative scene.");
            var context = NarrativeContext.FromCampaign(text, portraits, art, campaign.Snapshot());
            var line = NarrativeProjection.Story(aftermath, story.IdentityNameKeys, context, 0, false);
            var reply = NarrativeProjection.Story(aftermath, story.IdentityNameKeys, context, 1, false);
            var suffix = relief ? "reply" : "text";
            Check((context.LastBattleSignals?.Count(id => id == "mill_workers_clear") ?? 0) == (relief ? 1 : 0)
                && line.Text == text.Format($"story.c01.aftermath-01.beat.opposing-border-orders.{suffix}")
                && reply.Text == text.Format($"story.c01.aftermath-01.beat.evidence-and-decision.{suffix}"),
                "The grain ledger must acknowledge the actual evacuation exactly once, never by crossing the bank alone.");
            witnessSlot?.Invoke(definition, campaign.Snapshot());
            ReachOpening(campaign, "accept-truce", "c01-02");
            campaign.BeginBattle();
            Check(campaign.Battle!.Snapshot()["levelId"]!.GetValue<string>() == "c01-02", "Both actual outcomes must continue to the unchanged next level.");
            GD.Print($"C01_MILL_ROUTE_OK route={file} relief={relief} orders={actions.Count} turn={state["turn"]} carry=c01-02 hash={StateDigest.Hash(state)}");
        }

        static string MillPassage(JsonObject state)
        {
            var map = state["map"]!.AsObject();
            return map["tiles"]![10 * map["width"]!.GetValue<int>() + 20]!.GetValue<string>();
        }
    }

    internal static (JsonObject Save, JsonObject Order, int Defender) MillContactWitness(BattleEngine engine)
    {
        var gameText = GodotTextCatalog.LoadSimplifiedChinese();
        var presentation = BattleTextChecks.Session(engine, gameText);
        var levels = PresentationJson.Load<JsonArray>("res://data/grayflag-campaign-levels.json");
        var definition = PresentationJson.Load<JsonObject>("res://data/grayflag-campaign.json");
        var route = PresentationJson.Load<JsonObject>("res://tests/native/c01-steady-victory.json");
        var campaign = new GrayFlagCampaign(new CampaignApplicationRules(engine, presentation), definition, levels);
        ReachOpening(campaign, route["choice"]!.GetValue<string>(), "c01-01");
        campaign.BeginBattle();
        var battle = campaign.Battle!;
        foreach (var order in route["actions"]!.AsArray().OfType<JsonObject>())
        {
            if (!battle.IsComputerTurn && order["command"]?["ability"]?.GetValue<string>() == "attack")
            {
                var target = TacticalQueries.Position(order["command"]!["target"]!.AsObject());
                var defender = battle.Snapshot()["units"]!.AsArray().OfType<JsonObject>()
                    .Single(unit => TacticalQueries.Position(unit) == target)["id"]!.GetValue<int>();
                return (campaign.Save(), order, defender);
            }
            if (battle.IsComputerTurn)
                Check(EcmaJson.DeepEquals(engine.Ai.ChooseAction(battle.Snapshot()), order)
                    && battle.AdvanceComputerStep() is { Committed: true }, "Native contact witness opponent diverged.");
            else Check(battle.Dispatch(EcmaJson.ToElement(order), battle.Revision).Accepted,
                "Native contact witness approach was refused.");
        }
        throw new InvalidOperationException("The actual mill bridge witness contained no human attack.");
    }

    private static void ReachOpening(GrayFlagCampaign campaign, string choice, string levelId)
    {
        for (var step = 0; step < 48; step++)
        {
            var node = campaign.Node();
            switch (node["type"]!.GetValue<string>())
            {
                case "battle":
                    Check(node["level"]!.GetValue<string>() == levelId, $"Expected campaign level {levelId}.");
                    return;
                case "story":
                    campaign.Advance();
                    break;
                case "choice":
                    campaign.Choose(choice);
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected campaign node before {levelId}: {node}.");
            }
        }
        throw new InvalidOperationException($"Campaign did not reach {levelId}.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Run(BattleEngine engine, JsonObject level)
    {
        int passed = 0;
        IEnumerable<JsonObject> Units(JsonObject s) => s["units"]!.AsArray().Select(x => x!.AsObject());
        string Key(JsonObject u) => u["key"]!.GetValue<string>();
        void Require(bool yes, string name)
        {
            if (!yes)
                throw new InvalidOperationException(name);
            GD.Print("CONTRACT_PASS " + name);
            passed++;
        }
        string Status(JsonObject s, string id) => s["players"]!.AsArray()[0]!["objectiveStates"]![id]!["status"]!.GetValue<string>();
        void Kill(JsonObject s, Func<JsonObject, bool> target)
        {
            foreach (var u in Units(s).Where(target).ToArray())
                engine.Combat.Damage.Resolve(s, u["id"]!.GetValue<int>(), u["hp"]!.GetValue<double>(), false, _ => new JsonObject { ["type"] = "testDamage" }, _ => { });
        }
        bool Vanguard(JsonObject u) => new[] { "vanguard-1", "vanguard-2", "vanguard-archer" }.Contains(Key(u));
        var objectiveCell = level["scenario"]!["zones"]!.AsArray().OfType<JsonObject>()
            .Single(zone => zone["id"]!.GetValue<string>() == "central-village")["cells"]![0]!.AsObject();
        var objectiveX = objectiveCell["x"]!.GetValue<int>();
        var objectiveY = objectiveCell["y"]!.GetValue<int>();
        var objectiveIndex = objectiveY * level["width"]!.GetValue<int>() + objectiveX;
        void Own(JsonObject s, int owner) => s["map"]!["owners"]![objectiveIndex] = owner;
        var s = engine.CreateState(level);
        Own(s, 1);
        Require(engine.Victory.Evaluate(s, _ => { }) is null, "capture alone does not win");
        Require(Status(s, "village-control") == "completed", "control observes completed ownership");
        Own(s, 2);
        Kill(s, Vanguard);
        Require(engine.Victory.Evaluate(s, _ => { }) is not null, "documented existing control latch survives recapture");
        s = engine.CreateState(level);
        Kill(s, Vanguard);
        Require(engine.Victory.Evaluate(s, _ => { }) is null, "three vanguard alone do not win");
        Own(s, 1);
        Require(engine.Victory.Evaluate(s, _ => { }) is { Kind: "objectiveCompleted", Team: 1, Objective: "primary" }, "capture and three vanguard suffice");
        Require(Units(s).Any(u => Key(u) == "vanguard-cain") && Units(s).Any(u => Key(u) == "camp-bow"), "Cain and optional watch enemy can survive victory");
        s = engine.CreateState(level);
        Kill(s, u => u["owner"]!.GetValue<int>() == 2);
        var clear = engine.Victory.Evaluate(s, _ => { });
        Require(clear is { Kind: "lastTeamRemaining", Team: 1 }, "all enemy clearance is existing alternate victory");
        Require(Status(s, "village-control") == "active", "all enemy removal does not fabricate village control");
        s = engine.CreateState(level);
        Own(s, 1);
        Kill(s, u => Vanguard(u) || Key(u) == "campaign-laiya");
        engine.Victory.Evaluate(s, _ => { });
        Require(Status(s, "primary") == "failed", "Laiya failure dominates objective completion");
        s = engine.CreateState(level);
        Kill(s, u => Key(u) == "ridge-guard");
        // Detached scenario fixture supplies the death count normally owned by ActionExecutionContext.
        s["scenario"]!["eventCounts"]!["death"] = 1;
        var events = new List<JsonObject>();
        engine.Scenarios.Run(s, "afterAction", events.Add);
        Require(events.All(e => e["signal"]?.GetValue<string>() != "found_matching_orders"), "friendly death cannot reveal matching orders");
        var regression = level.DeepClone().AsObject();
        regression["scenario"]!["triggers"] = JsonNode.Parse("""
            [{"id":"matching-orders","timing":"afterAction",
              "condition":{"type":"eventCount","event":"death","op":"gte","value":1},
              "effects":[{"type":"emitSignal","signal":"found_matching_orders"}]}]
            """);
        var oldTrigger = engine.CreateState(regression);
        oldTrigger["scenario"]!["eventCounts"]!["death"] = 1;
        var oldEvents = new List<JsonObject>();
        engine.Scenarios.Run(oldTrigger, "afterAction", oldEvents.Add);
        Require(oldEvents.Any(e => e["signal"]?.GetValue<string>() == "found_matching_orders"),
            "death-count fixture detects the removed matching-orders trigger");
        var fixture = level.DeepClone().AsObject();
        var actor = fixture["units"]!.AsArray().Select(x => x!.AsObject()).Single(u => Key(u) == "campaign-torren");
        actor["x"] = objectiveX;
        actor["y"] = objectiveY;
        actor["hp"] = 49;
        var battle = engine.CreateBattle(fixture);
        var before = battle.Snapshot();
        var torren = Units(before).Single(u => Key(u) == "campaign-torren");
        Require(before["map"]!["owners"]![objectiveIndex]!.GetValue<int>() == 0, "standing on village is not capture");
        battle.Dispatch(new JsonObject { ["kind"] = "command", ["unit"] = torren["id"]!.DeepClone(), ["path"] = new JsonArray(new JsonObject { ["x"] = objectiveX, ["y"] = objectiveY }), ["command"] = new JsonObject { ["ability"] = "capture" } });
        var partial = battle.Snapshot();
        GD.Print("CAPTURE owner=" + partial["map"]!["owners"]![objectiveIndex] + " progress=" + partial["map"]!["captureProgress"]![objectiveIndex]);
        Require(partial["map"]!["owners"]![objectiveIndex]!.GetValue<int>() == 0, "partial capture does not transfer owner");
        Require(Status(partial, "village-control") == "active", "incomplete progressive capture stays active");
        GD.Print($"CONTRACTS {passed} passed");
    }
}
