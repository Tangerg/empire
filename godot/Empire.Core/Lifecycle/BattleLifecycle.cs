using System.Text.Json.Nodes;
using Empire.Core.State;
using Empire.Core.Statuses;
using Empire.Core.Tactics;
using static Empire.Core.State.StateJson;
using static Empire.Core.Lifecycle.TurnOrderSystem;

namespace Empire.Core.Lifecycle;

public sealed record BattleLifecycleRules(ReadOnlyContent Content, TurnOrderSystem Turns, ScenarioSystem Scenarios,
    VictorySystem Victory, ILifecycleEffects Effects, RoundIncome Income, StatusLifecycle Statuses, ActorRefresh Refresh);

/// <summary>Owns phase, round and actor-turn transitions. The caller's emitter owns event counting.</summary>
public sealed class BattleLifecycle
{
    private readonly JsonObject state;
    private readonly ReadOnlyContent catalog;
    private readonly StateContent content;
    private readonly Action<JsonObject> emit;
    private readonly ILifecycleEffects effects;
    private readonly RoundIncome income;
    private readonly StatusLifecycle statuses;
    private readonly ActorRefresh refresh;
    public TurnOrderSystem Turns
    {
        get;
    }
    public ScenarioSystem Scenarios
    {
        get;
    }
    public VictorySystem Victory
    {
        get;
    }

    public BattleLifecycle(BattleLifecycleRules rules, JsonObject state, Action<JsonObject> emit)
    {
        this.state = state;
        catalog = rules.Content;
        content = rules.Content.Source;
        this.emit = emit;
        effects = rules.Effects;
        income = rules.Income;
        statuses = rules.Statuses;
        refresh = rules.Refresh;
        Turns = rules.Turns;
        Scenarios = rules.Scenarios;
        Victory = rules.Victory;
    }

    public void Start()
    {
        Claim(Turns.Start(state, emit));
    }

    public void BeginPlaying()
    {
        state["deployment"] = null;
        state["phase"] = "playing";
        foreach (var unit in Units(state))
            unit["done"] = false;
        Start();
        emit(new JsonObject { ["type"] = "battleStarted", ["player"] = Integer(state, "currentPlayer"), ["turn"] = Integer(state, "turn") });
    }

    public void AdvanceTurn()
    {
        emit(new JsonObject { ["type"] = "turnEnd", ["player"] = Integer(state, "currentPlayer") });
        Scenarios.Run(state, "turnEnd", emit);
        BeginNextTurn();
    }

    internal void CompleteHandoff()
    {
        if (!NeedsLiveActivation())
            return;
        for (var remaining = Units(state).Count() + 1; NeedsLiveActivation(); remaining--)
        {
            if (remaining == 0)
                throw new DomainInvariantException("initiative rules exhausted the handoff's surviving actor budget");
            BeginNextTurn();
            if (Text(state, "phase") == "playing")
                ConcludeIfDecided();
        }

        bool NeedsLiveActivation() => Text(state, "phase") == "playing" && Turns.HasDepartedActiveUnit(state);
    }

    private void BeginNextTurn()
    {
        var handoff = Turns.Advance(state, emit);
        if (handoff.Exhausted)
        {
            ConcludeIfDecided();
            if (Text(state, "phase") != "over")
                Conclude(BattleConclusion.NoActors());
            return;
        }
        if (handoff.RoundAdvanced)
        {
            state["turn"] = Integer(state, "turn") + 1;
            AdvanceOverlayRound();
            emit(new JsonObject { ["type"] = "roundStart", ["turn"] = Integer(state, "turn") });
        }
        Claim(handoff);
        BeginActorTurn(handoff.RoundAdvanced);
    }

    public void AfterAction()
    {
        if (Text(state, "phase") != "playing")
            return;
        Scenarios.Run(state, "afterAction", emit);
        ConcludeIfDecided();
    }

    public void ConcludeIfDecided()
    {
        if (BattleConclusion.FromState(state) is not null)
            return;
        var contenders = Players(state).Where(candidate => IsTrue(candidate["alive"])).Select(candidate => Integer(candidate, "id")).ToArray();
        var result = Victory.Evaluate(state, emit);
        foreach (var id in contenders)
            if (!IsTrue(Player(state, id)["alive"]))
                emit(new JsonObject { ["type"] = "defeat", ["player"] = id });
        if (result is not null)
            Conclude(result);
    }

    private void Claim(TurnHandoff handoff)
    {
        state["currentPlayer"] = handoff.Player;
        Object(state["turnOrder"], "turnOrder")["activeUnit"] = handoff.ActiveUnit;
        state["actorTurns"] = Integer(state, "actorTurns") + 1;
    }

    private void Conclude(BattleConclusion conclusion)
    {
        conclusion.ValidateReferences(state);
        state["phase"] = "over";
        state["conclusion"] = conclusion.ToJson();
        emit(new JsonObject { ["type"] = "gameOver", ["conclusion"] = conclusion.ToJson() });
    }

    private void BeginActorTurn(bool roundAdvanced)
    {
        effects.ResolveDueCasts(state, emit);
        var owner = Integer(state, "currentPlayer");
        var active = Turns.ActiveUnit(state);
        var scope = Units(state).Where(unit => active is { } id ? Integer(unit, "id") == id : Integer(unit, "owner") == owner).ToArray();
        if (active is null || scope.Length > 0)
        {
            var started = new JsonObject { ["type"] = "turnStart", ["player"] = owner, ["turn"] = Integer(state, "turn") };
            if (active is { } id)
                started["activeUnit"] = id;
            emit(started);
        }
        var actors = scope.Select(unit => Integer(unit, "id")).ToArray();
        ApplyOverlayStatuses(scope);
        statuses.Resolve(state, actors, emit);
        if (active is null)
            income.Resolve(state, owner, emit);
        else if (roundAdvanced)
            foreach (var player in Players(state).Where(player => IsTrue(player["alive"])))
                income.Resolve(state, Integer(player, "id"), emit);
        refresh.Resolve(state, owner, actors, emit);
        Scenarios.Run(state, "turnStart", emit);
    }

    private void AdvanceOverlayRound() => Empire.Core.Terrain.BattleOverlays.AdvanceRound(state, emit);

    private void ApplyOverlayStatuses(IEnumerable<JsonObject> scope)
    {
        var battlefield = new TacticalBattlefield(state, content);
        foreach (var unit in scope)
            foreach (var overlay in battlefield.OverlaysAt(TacticalQueries.Position(unit)))
                if (content.Get("terrainOverlays", Text(overlay, "type"))["turnStartStatus"] is JsonObject effect)
                    StatusTransitions.Add(catalog, unit, Text(effect, "id"), Integer(effect, "duration"), null, emit);
    }
}
