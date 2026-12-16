using System.Text.Json.Nodes;
using Empire.Core.Determinism;
using Empire.Core.Engine;
using Empire.Core.Geometry;
using Empire.Core.Objectives;
using Empire.Core.Tactics;

internal static class ObjectiveUnitLocationChecks
{
    public static void Run(string oracleRoot)
    {
        var data = Path.GetFullPath(Path.Combine(oracleRoot, "../../data"));
        var engine = new BattleEngine(EcmaJson.Parse(File.ReadAllText(Path.Combine(data, "content-packs.json")))!.AsArray());
        var level = EcmaJson.Parse("""
        {"schema":3,"id":"test.objective-unit-locations","width":6,"height":4,"terrain":["......","...T.T","......","......"],"rules":{"fog":true},
         "units":[{"key":"scout","unit":"c01.banner-guard","owner":1,"x":1,"y":1,"facing":"east"},
                  {"key":"screen","unit":"c01.swordsman","owner":2,"x":2,"y":1,"facing":"west"},
                  {"key":"concealed","unit":"c01.roderick","owner":2,"x":3,"y":1,"facing":"west"}],
         "players":[{"id":1,"team":1,"color":"#336699","controller":"human","resources":{},
                     "objectives":[{"id":"mission","type":"all","objectives":[
                       {"id":"select","type":"eliminate","selector":{"keys":["screen","concealed"]}}]}]},
                    {"id":2,"team":2,"color":"#993333","controller":"ai","resources":{},"objectives":[{"id":"rout","type":"routEnemies"}]}]}
        """)!.AsObject();

        var state = engine.CreateState(level);
        HashSet<int> Visible(JsonObject snapshot)
        {
            var tiles = engine.Space.VisibleTiles(snapshot, 1);
            return snapshot["units"]!.AsArray().OfType<JsonObject>().Where(unit => engine.Space.IsUnitVisible(snapshot, 1, unit, tiles))
                .Select(unit => unit["id"]!.GetValue<int>()).ToHashSet();
        }
        ObjectiveProgress Project(JsonObject snapshot, IReadOnlySet<int>? observed = null) =>
            engine.Victory.Objectives(snapshot, 1, observed).Single().Children.Single();

        var visibility = Visible(state);
        var alternateLevel = level.DeepClone().AsObject();
        alternateLevel["units"]![2]!["x"] = 5;
        var alternate = engine.CreateState(alternateLevel);
        var tiles = engine.Space.VisibleTiles(state, 1);
        var board = engine.Space.Board(state);
        Require(visibility.SetEquals([1, 2]) && visibility.SetEquals(Visible(alternate))
            && tiles.SetEquals(engine.Space.VisibleTiles(alternate, 1))
            && tiles.Contains(board.IndexOf(new(3, 1))) && !tiles.Contains(board.IndexOf(new(5, 1))),
            "Both alternatives have the same observed units and tiles, but the first hid an enemy on a visible forest tile.");
        var before = EcmaJson.Stringify(state);
        var saveBefore = EcmaJson.Stringify(engine.SaveBattle(state, "2026-11-11T00:00:00.000Z"));
        var known = Project(state, visibility);
        var knownAlternate = Project(alternate, Visible(alternate));
        Require(known.Facts.GetProperty("remaining").GetInt32() == 2 && known.Facts.GetRawText() == knownAlternate.Facts.GetRawText()
            && known.TargetCells.Count == 0 && known.VisibleUnitTargetCells.SequenceEqual([new Coord(2, 1)])
            && known.VisibleUnitTargetCells.SequenceEqual(knownAlternate.VisibleUnitTargetCells),
            "Elimination counts every selected survivor but projects only a visible unit's current position.");
        Require(Project(state).VisibleUnitTargetCells.Count == 0 && Project(state, new HashSet<int>()).VisibleUnitTargetCells.Count == 0,
            "Missing or empty observation must not infer or expose any unit cells.");
        Require(EcmaJson.Stringify(state) == before && EcmaJson.Stringify(engine.SaveBattle(state, "2026-11-11T00:00:00.000Z")) == saveBefore,
            "Location queries must not write state or saves.");

        var statuses = TacticalQueries.Player(state, 1)["objectiveStates"]!.AsObject();
        statuses["select"]!["hidden"] = true;
        Require(Project(state, visibility).VisibleUnitTargetCells.Count == 0, "A hidden child goal must not disclose its visible unit's location.");
        statuses["select"]!["hidden"] = false;
        statuses["mission"]!["status"] = "inactive";
        Require(Project(state, visibility).VisibleUnitTargetCells.Count == 0, "An inactive ancestor must not locate a nested target.");
        statuses["mission"]!["status"] = "active";
        state["phase"] = "over";
        Require(Project(state, visibility).VisibleUnitTargetCells.Count == 0
            && known.VisibleUnitTargetCells.SequenceEqual([new Coord(2, 1)]), "Terminal state clears targets without mutating old projections.");
        Console.WriteLine("  Objective locations: same public fog observation, visible-forest concealment, opt-out, nested and terminal gates checked.");
    }

    private static void Require(bool passed, string why)
    {
        if (!passed) throw new Exception(why);
    }
}
