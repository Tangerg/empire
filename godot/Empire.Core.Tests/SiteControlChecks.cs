using System.Text.Json.Nodes;
using Empire.Core;
using Empire.Core.Determinism;
using Empire.Core.Engine;
using Empire.Core.Geometry;
using Empire.Core.Lifecycle;
using Empire.Core.Tactics;

internal static class SiteControlChecks
{
    public static void Run(string oracleRoot)
    {
        var packs = EcmaJson.Parse(File.ReadAllText(Path.Combine(oracleRoot, "../../data/content-packs.json")))!.AsArray();
        var engine = new BattleEngine(packs);
        var level = Fixture();
        var battle = engine.CreateBattle(level);
        var state = battle.Snapshot();
        var actor = TacticalQueries.RequireUnit(state, 1);
        var site = new Coord(1, 1);
        var plan = engine.Support.PlanCapture(state, actor, site);
        Require(plan is { Previous: 0, Contribution: 40, Progress: 40, Required: 80, Captured: false }, "Explicit site requirement and strength are independent.");
        Require(EcmaJson.DeepEquals(state, battle.Snapshot()), "Planning did not change battle state.");
        Require(engine.Support.PlanCapture(state, actor, new Coord(0, 0)) is null, "Non-sites do not admit capture.");
        var command = new JsonObject { ["kind"] = "command", ["unit"] = 1, ["path"] = TacticalQueries.PathJson([site]), ["command"] = new JsonObject { ["ability"] = "capture" } };
        var receipt = battle.Dispatch(command);
        var e = receipt.Events.Single(x => x["type"]!.GetValue<string>() == "capture");
        Require(EcmaJson.ToElement(e["progress"]).GetDouble() == .5 && !e["captured"]!.GetValue<bool>(), "Execution emits the planned first contribution and no premature owner transition.");
        var after = battle.Snapshot();
        Require(EcmaJson.ToElement(after["map"]!["captureProgress"]![6]).GetDouble() == 40 && after["map"]!["owners"]![6]!.GetValue<int>() == 0, "Partial progress is owned by the site.");
        var reloaded = engine.LoadSavedBattle(engine.SaveBattle(after));
        Require(EcmaJson.DeepEquals(after, reloaded.Snapshot()), "Partial site control saves and restores exactly.");
        var invalidProgress = after.DeepClone().AsObject();
        invalidProgress["map"]!["captureProgress"]![6] = 80;
        try { _ = engine.SaveBattle(invalidProgress); throw new Exception("Completed progress without ownership reset was saved."); }
        catch (DomainInvariantException) { }
        var invalidDocument = engine.SaveBattle(after);
        invalidDocument["state"]!["map"]!["captureProgress"]![6] = 80;
        try { _ = engine.LoadSavedBattle(invalidDocument); throw new Exception("Completed progress without ownership reset was loaded."); }
        catch (StoredDocumentException) { }
        var oldRules = engine.SaveBattle(after);
        oldRules["ruleset"]!["plugins"]!["engine.tactical-rules"] = 3;
        try { _ = engine.LoadSavedBattle(oldRules); throw new Exception("Obsolete ruleset was accepted."); }
        catch (StoredDocumentException) { }
        reloaded.Dispatch(new JsonObject { ["kind"] = "endTurn" });
        reloaded.Dispatch(new JsonObject { ["kind"] = "endTurn" });
        reloaded.Dispatch(new JsonObject { ["kind"] = "command", ["unit"] = 1,
            ["path"] = TacticalQueries.PathJson([site, new Coord(1, 0)]), ["command"] = new JsonObject { ["ability"] = "wait" } });
        Require(EcmaJson.ToElement(reloaded.Snapshot()["map"]!["captureProgress"]![6]).GetDouble() == 0, "Leaving an incomplete site resets its progress.");
        battle.Dispatch(new JsonObject { ["kind"] = "endTurn" });
        battle.Dispatch(new JsonObject { ["kind"] = "endTurn" });
        var next = battle.Snapshot();
        var nextActor = TacticalQueries.RequireUnit(next, 1);
        Require(engine.Support.PlanCapture(next, nextActor, site) is { Previous: 40, Contribution: 40, Progress: 80, Captured: true }, "The next legal capture finishes the site.");
        var completed = battle.Dispatch(command);
        Require(completed.Events.Any(x => x["type"]!.GetValue<string>() == "capture" && x["captured"]!.GetValue<bool>()), "Second committed capture transfers control.");
        Require(battle.Snapshot()["map"]!["owners"]![6]!.GetValue<int>() == 1 && EcmaJson.ToElement(battle.Snapshot()["map"]!["captureProgress"]![6]).GetDouble() == 0, "Completed site has one owner and no residual progress.");

        var wounded = battle.Snapshot();
        TacticalQueries.RequireUnit(wounded, 1)["hp"] = 60;
        var cell = new TacticalBattlefield(wounded, engine.Catalog).Cell(site);
        Require(cell.Owner == 1 && cell.OwnerTurnGrants.Single().Value == 37, "Site grants expose the authored override rather than the base terrain amount.");
        var forecast = RoundIncome.Plan(engine.Catalog, wounded, 1);
        Require(forecast.Sites.Count == 1 && forecast.Sites[0].At == site && forecast.Sites[0].Grants.Single().Value == 37,
            "The round income plan identifies the actual granting site.");
        Require(RoundIncome.Plan(engine.Catalog, wounded, 2).Sites.Count == 0, "The other player does not receive site income.");
        var health = new Empire.Core.State.UnitHealth(engine.Catalog, TacticalQueries.RequireUnit(wounded, 1));
        var expectedRecovery = health.HealingAmount(cell.RecoveryRate(1));
        Require(expectedRecovery == 20 && cell.RecoveryRate(2) == 0, "Only an owner's wounded unit receives site recovery.");
        var recovering = engine.LoadSavedBattle(engine.SaveBattle(wounded));
        recovering.Dispatch(new JsonObject { ["kind"] = "endTurn" });
        recovering.Dispatch(new JsonObject { ["kind"] = "endTurn" });
        var recovered = recovering.Snapshot();
        Require(EcmaJson.ToElement(TacticalQueries.RequireUnit(recovered, 1)["hp"]).GetDouble() == 60 + expectedRecovery, "Actual turn recovery matches the query.");
        Require(EcmaJson.ToElement(TacticalQueries.Player(recovered, 1)["resources"]!["funds"]!["current"]).GetDouble() == 37, "Actual turn income matches the site grant query.");

        var allied = level.DeepClone().AsObject();
        allied["players"]![1]!["team"] = 1;
        allied["players"]!.AsArray().Add(Player(3, 3));
        allied["units"]!.AsArray().Add(Unit("rival", "c01.archer", 3, 4, 2));
        allied["owners"] = new JsonArray(new JsonObject { ["x"] = 1, ["y"] = 1, ["owner"] = 2 });
        var alliedState = engine.CreateState(allied);
        Require(engine.Support.PlanCapture(alliedState, TacticalQueries.RequireUnit(alliedState, 1), site) is null, "A teammate's asset cannot be captured.");
        Require(!engine.CommandsAt(alliedState, TacticalQueries.RequireUnit(alliedState, 1), site).Any(x => x.Ability == "capture"), "Command options use the same allied-site eligibility.");

        var invalid = level.DeepClone().AsObject();
        invalid["rules"]!["captureContribution"] = 0;
        try { _ = engine.CreateState(invalid); throw new Exception("Invalid capture strength was accepted."); }
        catch (Empire.Core.Engine.BattleLevelException) { }

        var recruitPacks = packs.DeepClone().AsArray();
        var recruit = recruitPacks.OfType<JsonObject>().SelectMany(x => x["units"] is JsonArray units ? units.OfType<JsonObject>() : Array.Empty<JsonObject>())
            .Single(x => x["id"]!.GetValue<string>() == "soldier");
        recruit["recruitCosts"] = new JsonArray(new JsonObject { ["resource"] = "funds", ["amount"] = 60 }, new JsonObject { ["resource"] = "funds", ["amount"] = 60 });
        var recruitEngine = new BattleEngine(recruitPacks);
        var recruitLevel = Fixture();
        recruitLevel["terrain"]![0] = "b....";
        recruitLevel["owners"] = new JsonArray(new JsonObject { ["x"] = 0, ["y"] = 0, ["owner"] = 1 });
        recruitLevel["players"]![0]!["resources"] = new JsonObject { ["funds"] = new JsonObject { ["current"] = 50, ["capacity"] = null } };
        var recruitState = recruitEngine.CreateState(recruitLevel);
        var card = recruitEngine.Recruitment.Cards(recruitState, new Coord(0, 0)).Single(x => x.Unit == "soldier");
        Require(!card.Available && card.Refusal?.Code == "recruitment.insufficient_resources" && card.Costs.Single().Amount == 120, "One cost aggregation must drive recruitment UI and admission.");
        Require(!recruitEngine.Recruitment.Options(recruitState, new Coord(0, 0)).Contains("soldier"), "AI-facing options do not offer an unaffordable unit.");
    }

    internal static JsonObject Fixture() => new()
    {
        ["schema"] = 3, ["id"] = "test.site-control", ["width"] = 5, ["height"] = 3,
        ["terrain"] = new JsonArray(".....", ".v...", "....."),
        ["units"] = new JsonArray(Unit("capturer", "c01.swordsman", 1, 1, 1), Unit("other", "c01.archer", 2, 4, 1)),
        ["players"] = new JsonArray(Player(1, 1), Player(2, 2)),
        ["rules"] = new JsonObject { ["captureMode"] = "progressive", ["captureThreshold"] = 80, ["captureContribution"] = 40,
            ["siteResourceOverrides"] = new JsonObject { ["funds"] = 37 } }
    };

    private static JsonObject Player(int id, int team) => new()
    {
        ["id"] = id, ["team"] = team, ["color"] = "#336699", ["controller"] = "human", ["resources"] = new JsonObject { ["funds"] = new JsonObject { ["current"] = 0, ["capacity"] = null } },
        ["objectives"] = new JsonArray(new JsonObject { ["id"] = "route", ["type"] = "routEnemies" })
    };

    private static JsonObject Unit(string key, string type, int owner, int x, int y) => new()
    {
        ["key"] = key, ["unit"] = type, ["owner"] = owner, ["x"] = x, ["y"] = y
    };

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
