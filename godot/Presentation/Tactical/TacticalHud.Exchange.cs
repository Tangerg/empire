#nullable enable
using System.Linq;
using Godot;

namespace Empire.Presentation.Tactical;

public partial class TacticalHud
{
    private void MountExchange(VBoxContainer group, TacticalHudSection section)
    {
        var pair = new HBoxContainer { Name = "Exchange", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        pair.AddThemeConstantOverride("separation", UsesSplitExchange ? 20 : 6);
        Control parent = group;
        Control? slot = null;
        if (UsesSplitExchange)
        {
            slot = new Control { Name = "DuelExchangeSlot", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
            group.AddChild(slot);
            parent = slot;
        }
        parent.AddChild(pair);

        MountForecastContact(pair, section, "attacker", "counter", "#1c3443", "#719eac", "#83d2c1");
        var vector = Label("→", UsesSplitExchange ? 29 : 21, Accent);
        vector.Name = "ActionVector";
        vector.AutowrapMode = TextServer.AutowrapMode.Off;
        vector.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        vector.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        vector.MouseFilter = MouseFilterEnum.Ignore;
        if (UsesSplitExchange)
        {
            vector.CustomMinimumSize = new Vector2(134, 26);
            vector.HorizontalAlignment = HorizontalAlignment.Center;
        }
        pair.AddChild(vector);
        MountForecastContact(pair, section, "recipient", "strike", "#362a32", "#a77a6c", "#ecaa88");
        if (slot is not null)
        {
            var height = pair.GetCombinedMinimumSize().Y;
            slot.CustomMinimumSize = new Vector2(0, height);
            void FitExchange() => pair.Size = new Vector2(slot.Size.X, height);
            slot.Resized += FitExchange;
            pair.SortChildren += QueueDuelLayout;
            FitExchange();
        }
    }

    private void ForecastMetric(Container line, string nodeName, string value, int size, Color ink, bool numbers = false)
    {
        var metric = Label(value, size, ink);
        metric.Name = nodeName;
        metric.AutowrapMode = TextServer.AutowrapMode.Off;
        metric.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        metric.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        metric.MouseFilter = MouseFilterEnum.Ignore;
        if (numbers && numericFont is not null)
            metric.AddThemeFontOverride("font", numericFont);
        line.AddChild(metric);
    }

    private void MountRecovery(VBoxContainer group, TacticalHudSection section) =>
        MountForecastContact(group, section, "recipient", "heal-preview", "#173731", "#538a79", "#a1edc0");

    private void MountForecastContact(Container parent, TacticalHudSection section, string key, string impact,
        string background, string border, string health)
    {
        var identity = section.Rows.Single(row => row.Key == key);
        var damage = section.Rows.Single(row => row.Key == impact);
        var card = new PanelContainer
        {
            Name = key,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 1,
            MouseFilter = UsesSplitExchange ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore
        };
        card.AddThemeStyleboxOverride("panel", presentation.TranslucentFieldChrome
            ? TacticalHudStyle.FieldVeil(background + (UsesSplitExchange ? "a5" : "78"), UsesSplitExchange ? 11 : 7)
            : TacticalHudStyle.PixelPanel(background, 7, border));
        parent.AddChild(card);
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 4);
        card.AddChild(column);
        var headline = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        headline.AddThemeConstantOverride("separation", 8);
        column.AddChild(headline);
        if (identity.UnitIcon is { } subject && art is not null)
        {
            headline.AddChild(new TextureRect
            {
                Name = "Face",
                Texture = art.Portrait(subject),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = presentation.NativeHud ? TextureFilterEnum.Linear : TextureFilterEnum.Nearest,
                CustomMinimumSize = Vector2.One * (UsesSplitExchange ? 61 : 36),
                MouseFilter = MouseFilterEnum.Ignore
            });
        }
        var name = Label(identity.Label, UsesSplitExchange ? 22 : 16, TacticalHudStyle.Ink);
        name.Name = "CallSign";
        name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        name.AutowrapMode = TextServer.AutowrapMode.Off;
        name.MouseFilter = MouseFilterEnum.Ignore;
        headline.AddChild(name);
        if (presentation.PortraitStage && damage.Impact is { } result
            && damage.Gauge is { Before: { } beforeHp } healthPreview)
        {
            var readout = new HBoxContainer { Name = "ImpactReadout", MouseFilter = MouseFilterEnum.Ignore,
                CustomMinimumSize = new Vector2(0, 39) };
            readout.AddThemeConstantOverride("separation", 8);
            column.AddChild(readout);
            ForecastMetric(readout, "ImpactCaption", result.Caption, 13, new Color("#e5d8ca"));
            if (result.Magnitude is not null)
                ForecastMetric(readout, "ImpactValue", result.Magnitude, UsesSplitExchange ? impact == "strike" ? 36 : 30 : impact == "strike" ? 30 : 26,
                    new Color(impact switch { "heal-preview" => "#b6f2cd", "strike" => "#ffbc9b", _ => "#ffd9bc" }), numbers: true);
            if (UsesSplitExchange && impact == "strike" && result.Reasons.Count > 0)
                ForecastMetric(readout, "ImpactReasons", string.Join(" · ", result.Reasons.Select(reason => reason.Label)),
                    15, new Color("#e5d8ca"));
            var vitality = new HBoxContainer { Name = "ProjectedHealth", MouseFilter = MouseFilterEnum.Ignore };
            vitality.AddThemeConstantOverride("separation", 6);
            column.AddChild(vitality);
            ForecastMetric(vitality, "HealthCaption", "HP", 12, new Color(health));
            ForecastMetric(vitality, "HealthBefore", beforeHp.ToString("0.##"), 17, new Color("#d0d8d4"), numbers: true);
            ForecastMetric(vitality, "HealthTransition", "→", 13, new Color("#adbbb8"));
            ForecastMetric(vitality, "HealthAfter", healthPreview.Value.ToString("0.##"), 21, TacticalHudStyle.Ink, numbers: true);
        }
        else
        {
            var forecast = Label(damage.Label, presentation.NativeHud ? 15 : 12, new Color("#ecdfca"));
            forecast.Name = impact;
            forecast.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            forecast.AutowrapMode = TextServer.AutowrapMode.Off;
            forecast.MouseFilter = MouseFilterEnum.Ignore;
            column.AddChild(forecast);
        }
        if (damage.Gauge is not { Maximum: > 0, Before: { } before } meter)
            return;
        var track = new ColorRect { Name = "HealthTrack", Color = new Color("#101924"), CustomMinimumSize = new Vector2(0, 6), MouseFilter = MouseFilterEnum.Ignore };
        column.AddChild(track);
        var start = Mathf.Clamp((float)(before / meter.Maximum), 0, 1);
        var end = Mathf.Clamp((float)(meter.Value / meter.Maximum), 0, 1);
        if (end > start)
            Fill("ForecastGain", start, end, new Color("#a4f0c1"));
        else if (start > end)
            Fill("ForecastLoss", end, start, new Color("#c66f62"));
        Fill("ForecastRemaining", 0, Mathf.Min(start, end),
            new Color(impact == "heal-preview" ? "#467f78" : health));

        void Fill(string id, float left, float right, Color ink)
        {
            var area = new ColorRect { Name = id, Color = ink, MouseFilter = MouseFilterEnum.Ignore };
            track.AddChild(area);
            Place(area, left, 0, right, 1, 0, 0, 0, 0);
        }
    }
}
