#nullable enable
using System.Linq;
using Godot;

namespace Empire.Presentation.Tactical;

public partial class TacticalHud
{
    private void MountExchange(VBoxContainer group, TacticalHudSection section)
    {
        var pair = new HBoxContainer { Name = "Exchange", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        pair.AddThemeConstantOverride("separation", 6);
        group.AddChild(pair);

        Contact("attacker", "counter", "#1c3443", "#719eac", "#83d2c1");
        var vector = Label("→", 21, Accent);
        vector.Name = "ActionVector";
        vector.AutowrapMode = TextServer.AutowrapMode.Off;
        vector.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        vector.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        vector.MouseFilter = MouseFilterEnum.Ignore;
        pair.AddChild(vector);
        Contact("recipient", "strike", "#362a32", "#a77a6c", "#ecaa88");

        void Contact(string key, string impact, string background, string border, string health)
        {
            var identity = section.Rows.Single(row => row.Key == key);
            var damage = section.Rows.Single(row => row.Key == impact);
            var card = new PanelContainer
            {
                Name = key,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsStretchRatio = 1,
                MouseFilter = MouseFilterEnum.Ignore
            };
            card.AddThemeStyleboxOverride("panel", presentation.TranslucentFieldChrome
                ? TacticalHudStyle.FieldVeil(background + "78", 7, border + "aa")
                : TacticalHudStyle.PixelPanel(background, 7, border));
            pair.AddChild(card);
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
                    CustomMinimumSize = new Vector2(36, 36),
                    MouseFilter = MouseFilterEnum.Ignore
                });
            }
            var name = Label(identity.Label, 16, TacticalHudStyle.Ink);
            name.Name = "CallSign";
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            name.AutowrapMode = TextServer.AutowrapMode.Off;
            name.MouseFilter = MouseFilterEnum.Ignore;
            headline.AddChild(name);
            var forecast = Label(damage.Label, presentation.NativeHud ? 15 : 12, new Color("#ecdfca"));
            forecast.Name = impact;
            forecast.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            forecast.AutowrapMode = TextServer.AutowrapMode.Off;
            forecast.MouseFilter = MouseFilterEnum.Ignore;
            column.AddChild(forecast);
            if (damage.Gauge is not { Maximum: > 0, Before: { } before } meter)
                return;
            var track = new ColorRect { Name = "HealthTrack", Color = new Color("#101924"), CustomMinimumSize = new Vector2(0, 6), MouseFilter = MouseFilterEnum.Ignore };
            column.AddChild(track);
            var start = Mathf.Clamp((float)(before / meter.Maximum), 0, 1);
            var end = Mathf.Clamp((float)(meter.Value / meter.Maximum), 0, 1);
            Fill("ForecastLoss", end, start, new Color("#c66f62"));
            Fill("ForecastRemaining", 0, end, new Color(health));

            void Fill(string id, float left, float right, Color ink)
            {
                var area = new ColorRect { Name = id, Color = ink, MouseFilter = MouseFilterEnum.Ignore };
                track.AddChild(area);
                Place(area, left, 0, right, 1, 0, 0, 0, 0);
            }
        }
    }
}
