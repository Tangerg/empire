using System.Text.Json.Nodes;
using Empire.Localization;
using Empire.Presentation;
using Godot;

namespace Empire.Application;

/// <summary>Native standalone first-level host, isolated from Gray Flag campaign progression.</summary>
public partial class CampaignOpeningGame : Node
{
    private CampaignOpeningContent content = null!;
    private SessionPresentationText presentation = null!;
    private GrayFlagSession session = null!;
    private BattleScreen screen = null!;
    private readonly AiTurnPacer computer = new();

    public override void _Ready()
    {
        var argument = OS.GetCmdlineUserArgs().Single(value => value.StartsWith("--opening=", StringComparison.Ordinal));
        content = CampaignOpeningContent.Load(argument["--opening=".Length..]);
        TranslationServer.SetLocale(GodotTextCatalog.Locale);
        presentation = content.Presentation(GodotTextCatalog.LoadSimplifiedChinese());
        Restart();
    }

    private void Restart()
    {
        computer.Cancel();
        if (IsInstanceValid(screen))
        {
            RemoveChild(screen);
            screen.QueueFree();
        }
        var (engine, level, _) = content;
        session = new GrayFlagSession(new(engine, presentation, new JsonArray()), level);
        var scene = AuthoredScene.Load($"res://data/scenes/{level["id"]!.GetValue<string>()}.json");
        var registration = engine.CreateState(level)["map"]!.AsObject();
        var rendering = BoardSceneRendering.Load(scene, level, registration);
        var grid = engine.Grids.Get(level["rules"]?["grid"]?.GetValue<string>() ?? "square4");
        screen = new BattleScreen();
        AddChild(screen);
        screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        screen.BindSession(new(presentation.Messages, presentation.Battle, PortraitCatalogResources.Load(), session,
            new(AssetCatalog.Load(actorArtPath: scene.ActorArtPath), EnvironmentCatalog.Load(), grid, engine.Catalog, rendering.Plane)),
            level, scene);
        screen.ConfigureGround(rendering.Ground);
        screen.ConfigureDynamicState();
        screen.BindApplicationActions(onRestart: Restart);
        GD.Print($"OPENING_SCREEN {level["id"]} revision={screen.DisplayedRevision} issues={screen.Board.RenderingIssueCount}");
    }

    public override void _Process(double delta)
    {
        if (!IsInstanceValid(screen))
            return;
        computer.Tick(Time.GetTicksMsec(), session.IsComputerTurn, screen.IsPresenting,
            () => session.AdvanceComputerStep(screen.AppendMessage)
                ?? throw new Empire.Core.DomainInvariantException("AI turn changed before its synchronous commit"),
            () => { screen.Refresh(); return screen.IsPresenting; }, screen.SetApplicationBusy);
    }
}
