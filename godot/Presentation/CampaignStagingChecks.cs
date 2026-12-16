using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Empire.Core.Determinism;
using Empire.Core.Engine;
using Empire.Presentation.Feedback;
using Empire.Localization;
using System.Globalization;
using Godot;
using Empire.Presentation.Tactical;

namespace Empire.Presentation;

public partial class CampaignStagingChecks : Node
{
    private int assertions;
    public override async void _Ready()
    {
        try
        {
            var arguments = OS.GetCmdlineUserArgs();
            if (arguments.Length != 1)
                throw new ArgumentException("Pass staging source oracle JSON after --");
            var oracle = EcmaJson.Parse(System.IO.File.ReadAllText(arguments[0]))!.AsObject();
            var item = oracle["cases"]!.AsArray().OfType<JsonObject>().First();
            var nativeCatalog = ResourceLoader.Load<Translation>(GodotTextCatalog.ResourcePath);
            var catalog = nativeCatalog.GetMessageList().ToDictionary(key => key, key => nativeCatalog.GetMessage(key).ToString(), StringComparer.Ordinal);
            foreach (var message in oracle["testMessages"]!.AsObject())
                catalog.Add(message.Key, message.Value!.GetValue<string>());
            var messages = new GameText(key => catalog.GetValueOrDefault(key), CultureInfo.GetCultureInfo("zh-CN"));
            JsonObject FixtureMetadata()
            {
                var value = PresentationJson.Load<JsonObject>("res://data/grayflag-staging.json");
                foreach (var (target, fixture) in new[] { ("resourceLabelKeys", "testResourceLabelKeys"), ("relationLabelKeys", "testRelationLabelKeys") })
                    foreach (var label in oracle[fixture]!.AsObject())
                        value[target]![label.Key] = label.Value!.DeepClone();
                return value;
            }
            var metadata = FixtureMetadata();
            void RemoveArt(JsonNode? value)
            {
                if (value is not JsonObject obj)
                    return;
                if (obj.ContainsKey("source") && obj.ContainsKey("resourcePath"))
                    obj["resourcePath"] = null;
                foreach (var child in obj.ToArray())
                    RemoveArt(child.Value);
            }
            RemoveArt(metadata);
            var identities = StoryDocument.Load(messages).IdentityNameKeys;
            var engine = new BattleEngine(PresentationJson.Load<JsonArray>("res://data/content-packs.json"));
            var portraits = PortraitCatalogResources.Load();
            var missingPortraits = new PortraitCatalog(portraits.Portraits.Select(pair => new KeyValuePair<string, PortraitAsset>(pair.Key,
                new($"res://assets/runtime/narrative-static/char-missing-{pair.Key}.png", pair.Value.Sha256))));
            var presentationText = new CampaignStagingText(messages, BattleTextChecks.Load(engine, messages), id => IdentityNames.Resolve(messages, identities, id));
            var nativeLevels = PresentationJson.Load<JsonArray>("res://data/grayflag-campaign-levels.json").OfType<JsonObject>()
                .ToDictionary(level => level["id"]!.GetValue<string>(), StringComparer.Ordinal);
            System.Text.Json.JsonElement NativeLevel(JsonNode fixture) =>
                EcmaJson.ToElement(nativeLevels[fixture["level"]!["id"]!.GetValue<string>()]);
            // Frozen presentation cases explicitly provide the historical opening ratios.
            IReadOnlyDictionary<string, double> FixtureHealth(JsonNode fixture) => fixture["state"]!["roster"]!.AsObject()
                .ToDictionary(entry => entry.Value!["id"]!.GetValue<string>(), entry => entry.Value!["hpRatio"]!.GetValue<double>(), StringComparer.Ordinal);
            CampaignStagingView View(bool pending) => CampaignStaging.Create(presentationText, missingPortraits, EcmaJson.ToElement(item["state"]),
                EcmaJson.ToElement(item["node"]), NativeLevel(item), EcmaJson.ToElement(metadata), pending, FixtureHealth(item));
            var assets = AssetCatalog.Load();
            var unitArt = TacticalHudArt.Load(assets, portraits);
            var view = View(false);
            var screen = new CampaignStagingScreen();
            AddChild(screen);
            var starts = 0;
            var exits = 0;
            screen.ShowStaging(view, unitArt, () => starts++, () => exits++);
            var card = Descendants(screen).OfType<PanelContainer>().Single(node => node.Name == "StagingCard");
            Require((card is DispatchPanel || card.GetThemeStylebox("panel") is StyleBoxFlat { BgColor.A: > .60f, BorderWidthTop: 0 })
                && Descendants(card).OfType<Label>().Any(label => label.Text == view.RosterHeading) &&
                Descendants(card).OfType<Label>().Any(label => label.Text == view.StateHeading),
                "Staging facts must remain on a readable surface independent of the illustration beneath them.");
            var text = string.Join("\n", Descendants(screen).OfType<Label>().Select(label => label.Text));
            foreach (var value in new[] { view.Title, view.Description, view.Eyebrow, view.ChapterHeading, view.Progress,
                view.RosterHeading, view.StateHeading, view.ActionNote })
                Require(text.Contains(value, StringComparison.Ordinal), $"Staging omitted source text: {value}");
            foreach (var unit in view.Roster)
            {
                Require(text.Contains(unit.Name, StringComparison.Ordinal) && text.Contains(unit.Status, StringComparison.Ordinal), "Roster omitted source unit status");
                var row = Descendants(screen).OfType<HBoxContainer>().Single(node => node.Name == "Roster_" + unit.Id);
                var picture = row.GetNode<TextureRect>("Avatar");
                Require(picture.Texture is AtlasTexture, "Unavailable portraits must use selected actual unit sprites, not a geometric placeholder");
                var expected = unitArt.Portrait(new TacticalHudPortrait(unit.UnitType, unit.ActorKey, "#ffffff"));
                Require(picture.Texture == expected || picture.Texture is AtlasTexture framed && framed.Atlas == expected,
                    "Roster fallback must use the same registered face portrait as the battle HUD.");
                Require(picture.StretchMode == TextureRect.StretchModeEnum.KeepAspectCentered,
                    "Roster portrait must preserve its aspect ratio.");
            }
            Require(screen.RenderingDiagnostics.Any(value => value.Contains("campaign backdrop", StringComparison.Ordinal)) &&
                text.Contains(view.ArtworkFailureLabel, StringComparison.Ordinal) &&
                !screen.RenderingDiagnostics.Any(value => text.Contains(value, StringComparison.Ordinal)),
                "Missing staging art must retain precise diagnostics while showing only the localized failure notice");
            foreach (var unit in view.Roster.Where(unit => unit.Portrait is not null))
                Require(screen.RenderingDiagnostics.Any(value => value.Contains($"portrait {unit.Id}", StringComparison.Ordinal)), "Missing authored portrait must be reported");
            NavigationButton(screen, "StartBattle").EmitSignal(Button.SignalName.Pressed);
            Require(starts == 0, "Native staging intent must wait until input dispatch completes");
            screen.ShowStaging(view, unitArt, () => starts++, () => exits++);
            await Layout();
            Require(starts == 0 && exits == 0, "Rebinding must cancel queued staging intent");
            var oldButton = NavigationButton(screen, "StartBattle");
            var oldExit = NavigationButton(screen, "CampaignExit");
            Require(oldExit.AccessibilityName == view.ExitLabel, "Shared shell exit must retain the source accessible label");
            Require(oldButton.Text == view.StartLabel, "First entry label must match source");
            oldButton.EmitSignal(Button.SignalName.Pressed);
            oldButton.EmitSignal(Button.SignalName.Pressed);
            await Layout();
            Require(starts == 1 && oldButton.Disabled && oldExit.Disabled, "Start callback must run once and disable sibling exit");
            oldExit.EmitSignal(Button.SignalName.Pressed);
            await Layout();
            Require(exits == 0, "Shared-shell exit escaped a submitted Start action");
            var reentry = View(true);
            screen.ShowStaging(reentry, unitArt, () => starts++, () => exits++);
            oldButton.EmitSignal(Button.SignalName.Pressed);
            oldExit.EmitSignal(Button.SignalName.Pressed);
            await Layout();
            Require(starts == 1 && exits == 0, "Stale Start/Exit callbacks after rebind must not navigate");
            var newButton = NavigationButton(screen, "StartBattle");
            var newExit = NavigationButton(screen, "CampaignExit");
            Require(newButton.Text == "重新进入战斗 →", "Reentry must not be called resume or continue");
            Require(Descendants(screen).OfType<Label>().Any(label => label.Text == reentry.ActionNote
                && label.Text.Contains("从本关开局重新开始", StringComparison.Ordinal)
                && (reentry.LevelId != "c01-01" || !label.Text.Contains("960", StringComparison.Ordinal))),
                "Reentry must disclose restart semantics without an obsolete C01 size hint.");
            var buttonParent = newButton.GetParent();
            buttonParent.RemoveChild(newButton);
            Require(screen.IsInsideTree() && !newButton.IsInsideTree(), "Detached-button regression must leave its screen mounted");
            newButton.EmitSignal(Button.SignalName.Pressed);
            await Layout();
            Require(starts == 1, "Detached Start button must not act on campaign state while its screen stays mounted");
            buttonParent.AddChild(newButton);
            var exitParent = newExit.GetParent();
            exitParent.RemoveChild(newExit);
            newExit.EmitSignal(Button.SignalName.Pressed);
            await Layout();
            Require(exits == 0, "Detached shared-shell Exit must not navigate while its screen stays mounted");
            exitParent.AddChild(newExit);
            RemoveChild(screen);
            newButton.EmitSignal(Button.SignalName.Pressed);
            newExit.EmitSignal(Button.SignalName.Pressed);
            await Layout();
            Require(starts == 1 && exits == 0, "Unmounted Start/Exit callbacks must not act on campaign state");
            AddChild(screen);
            newButton.EmitSignal(Button.SignalName.Pressed);
            newExit.EmitSignal(Button.SignalName.Pressed);
            await Layout();
            Require(starts == 1 && exits == 0, "Remount alone must not revive stale Start/Exit callbacks");
            screen.ShowStaging(view, unitArt, () => starts++, () => exits++);
            var reboundStart = NavigationButton(screen, "StartBattle");
            var reboundExit = NavigationButton(screen, "CampaignExit");
            reboundExit.EmitSignal(Button.SignalName.Pressed);
            reboundExit.EmitSignal(Button.SignalName.Pressed);
            reboundStart.EmitSignal(Button.SignalName.Pressed);
            await Layout();
            Require(exits == 1 && starts == 1 && reboundExit.Disabled && reboundStart.Disabled, "Exit must be single-use and block sibling Start");
            screen.ShowStaging(view, unitArt, () => starts++, () => exits++);
            reboundExit.EmitSignal(Button.SignalName.Pressed);
            reboundStart.EmitSignal(Button.SignalName.Pressed);
            await Layout();
            Require(exits == 1 && starts == 1, "A new staging binding revived previously submitted navigation");
            NavigationButton(screen, "StartBattle").EmitSignal(Button.SignalName.Pressed);
            await Layout();
            Require(starts == 2 && exits == 1, "Remounted and explicitly rebound screen must accept one new action");
            metadata = FixtureMetadata();
            foreach (var sourceCase in oracle["cases"]!.AsArray().OfType<JsonObject>())
            {
                var live = CampaignStaging.Create(presentationText, portraits, EcmaJson.ToElement(sourceCase["state"]), EcmaJson.ToElement(sourceCase["node"]),
                    NativeLevel(sourceCase), EcmaJson.ToElement(metadata), sourceCase["pending"]!.GetValue<bool>(), FixtureHealth(sourceCase));
                screen.ShowStaging(live, unitArt, () => starts++, () => exits++);
                Require(screen.RenderingDiagnostics.Count == 0, $"Real exported staging art is incomplete: {string.Join("; ", screen.RenderingDiagnostics)}");
                foreach (var unit in live.Roster.Where(unit => unit.Portrait is not null))
                {
                    var row = Descendants(screen).OfType<HBoxContainer>().Single(node => node.Name == "Roster_" + unit.Id);
                    var texture = row.GetNode<TextureRect>("Avatar").Texture;
                    while (texture is AtlasTexture framed)
                        texture = framed.Atlas;
                    Require(texture.ResourcePath == unit.Portrait!.ResourcePath,
                        "Exported named portrait must be used instead of the unit-sprite fallback");
                }
            }
            RemoveChild(screen);
            screen.QueueFree();
            GD.Print($"Campaign staging native checks passed: {assertions} assertions.");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
    private static Button NavigationButton(Node root, string name) => Descendants(root).OfType<Button>().Single(button => button.Name == name);
    private static IEnumerable<Node> Descendants(Node root)
    {
        foreach (var child in root.GetChildren())
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }
    private async System.Threading.Tasks.Task Layout()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private void Require(bool condition, string message)
    {
        assertions++;
        if (!condition)
            throw new Exception(message);
    }
}
