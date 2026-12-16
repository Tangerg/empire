#nullable enable
using System.Collections.Generic;
using System.Text.Json;

namespace Empire.Presentation.Tactical;

public enum TacticalHudIntentKind
{
    Command, Tactic, Recruit, DeployPick, Disembark, Back, Action, FocusObjective, FocusUnit, ConfirmPreview
}
public sealed record TacticalHudIntent(TacticalStamp Stamp, TacticalHudIntentKind Kind, string? Key = null,
    int? Unit = null, JsonElement? Action = null, TacticalSelectionContext? Context = null, TacticalHit? Target = null);
public sealed record TacticalHudRow(string Key, string Label, string Hint = "", bool Enabled = true,
    bool Selected = false, TacticalHudIntent? Intent = null, string? Icon = null, TacticalHudPortrait? UnitIcon = null, TacticalHudGauge? Gauge = null, IReadOnlyList<BoardCell>? TargetCells = null, TacticalHudImpact? Impact = null, bool DisclosedOnly = false);
public sealed record TacticalHudImpact(string Caption, string? Magnitude)
{
    // Value slots keep identical forecasts equal when the HUD retains its mounted cards.
    private readonly (TacticalHudStrikeReason? First, TacticalHudStrikeReason? Second) reasons;

    public IReadOnlyList<TacticalHudStrikeReason> Reasons
    {
        get => reasons switch
        {
            ({ } first, { } second) => System.Array.AsReadOnly(new[] { first, second }),
            ({ } first, null) => System.Array.AsReadOnly(new[] { first }),
            _ => System.Array.Empty<TacticalHudStrikeReason>()
        };
        init => reasons = value.Count switch
        {
            0 => default,
            1 => (value[0], null),
            2 => (value[0], value[1]),
            _ => throw new System.ArgumentException("A primary strike can show at most two short reasons.", nameof(value))
        };
    }
}
public sealed record TacticalHudStrikeReason(string Id, string Label);
public sealed record TacticalHudSection(string Key, string Title, IReadOnlyList<TacticalHudRow> Rows);
/// <summary>Detached immutable presentation facts. No widget may originate a battle transition.</summary>
public sealed record TacticalHudGauge(double Value, double Maximum, double? Before = null);
public sealed record TacticalHudPortrait(string UnitType, string? ActorKey, string TeamColor);
public sealed record TacticalHudPartyMember(int Id, string Name, TacticalHudPortrait Portrait, TacticalHudGauge Health,
    bool Ready, bool Selected, bool CanInspect);
public sealed record TacticalHudProjection(TacticalStamp Stamp, string Hint, IReadOnlyList<TacticalHudSection> Sections, TacticalHudPortrait? Portrait = null, bool Busy = false, string CloseLabel = "×", TacticalHit? DossierSubject = null, string ReadingHint = "", IReadOnlyList<TacticalHudPartyMember>? Party = null, TacticalHudSection? LandingTerrain = null);
