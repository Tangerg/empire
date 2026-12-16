#nullable enable
using Godot;
using System.Linq;
using System.Collections.Generic;

namespace Empire.Presentation.Tactical;

/// <summary>Shared native battle chrome; terrain and team art keep their own palette.</summary>
public static class TacticalHudStyle
{
    public static readonly Color Ink = new("#efe2bf");
    public static readonly Color Muted = new("#b6aa8e");
    public static readonly Color Gold = new("#dec383");
    public static readonly Color Line = new("#69573d");

    public static StyleBoxFlat Panel(string fill, int padding = 12, string border = "#69573d") => new()
    {
        BgColor = new Color(fill),
        BorderColor = new Color(border),
        BorderWidthLeft = 1,
        BorderWidthRight = 1,
        BorderWidthTop = 1,
        BorderWidthBottom = 1,
        CornerRadiusTopLeft = 3,
        CornerRadiusTopRight = 3,
        CornerRadiusBottomLeft = 3,
        CornerRadiusBottomRight = 3,
        ContentMarginLeft = padding,
        ContentMarginRight = padding,
        ContentMarginTop = padding,
        ContentMarginBottom = padding
    };

    public static void PaperButton(Button button)
    {
        foreach (var state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            button.AddThemeColorOverride(state, new Color("#453921"));
        button.AddThemeColorOverride("font_disabled_color", new Color("#67583f"));
        foreach (var state in new[] { "normal", "disabled" })
            button.AddThemeStyleboxOverride(state, Panel("#00000000", 2, "#00000000"));
        button.AddThemeStyleboxOverride("hover", Panel("#a58c4422", 2, "#795a2b"));
        foreach (var state in new[] { "pressed", "hover_pressed" })
            button.AddThemeStyleboxOverride(state, Panel("#a58c4444", 2, "#795a2b"));
        button.AddThemeStyleboxOverride("focus", Panel("#00000000", 2, "#795a2b"));
    }

    public static TextureRect PaintedImage(string fileName, Rect2 region) => new()
    {
        Texture = new AtlasTexture
        {
            Atlas = ResourceLoader.Load<Texture2D>("res://assets/native/hud/" + fileName),
            Region = region
        },
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.Scale,
        TextureFilter = CanvasItem.TextureFilterEnum.Linear,
        MouseFilter = Control.MouseFilterEnum.Ignore
    };

    public static Control CommandTray(TacticalHudPresentation profile)
    {
        if (profile.PlainSurfaces)
            return SlatePlate(profile);
        const float density = .15f;
        var surface = new Control { MouseFilter = Control.MouseFilterEnum.Stop };
        var frame = new NinePatchRect
        {
            Texture = new AtlasTexture
            {
                Atlas = ResourceLoader.Load<Texture2D>("res://assets/native/hud/command-tray-v1.png"),
                Region = new Rect2(12, 136, 2148, 426)
            },
            PatchMarginLeft = 140,
            PatchMarginRight = 140,
            PatchMarginTop = 80,
            PatchMarginBottom = 80,
            TextureFilter = CanvasItem.TextureFilterEnum.Linear,
            Scale = Vector2.One * density,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        surface.AddChild(frame);
        surface.Resized += () => frame.Size = surface.Size / density;
        return surface;
    }

    public static void OrderBadge(Button button, TacticalHudPresentation? profile = null, bool prominent = false)
    {
        if (prominent && profile is { NativeHud: true, TranslucentFieldChrome: false })
        {
            // Native focus/press semantics; the branded face comes from the
            // existing generated campaign artwork, not the battlefield pass.
            PlainButton(button, profile, 10, prominent: true);
            CampaignUiStyle.FieldAction(button, primary: true);
            return;
        }
        if (profile is { PlainSurfaces: true })
        {
            PlainButton(button, profile, 10, prominent);
            return;
        }
        var empty = new StyleBoxEmpty
        {
            ContentMarginLeft = 10,
            ContentMarginRight = 10,
            ContentMarginTop = 4,
            ContentMarginBottom = 8
        };
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" })
            button.AddThemeStyleboxOverride(state, empty);
        var plate = new TacticalOrderBadge { Source = button, Prominent = prominent, MouseFilter = Control.MouseFilterEnum.Ignore, ShowBehindParent = true };
        button.AddChild(plate);
        plate.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        // BaseButton owns hover, keyboard focus, press, toggle and disabled state.
        // Its native draw invalidation also covers programmatic Disabled changes.
        button.Draw += plate.QueueRedraw;
    }

    public static StyleBoxFlat CartoonPanel(string fill, int padding, string border)
    {
        var panel = Panel(fill, padding, border);
        panel.BorderWidthLeft = panel.BorderWidthRight = panel.BorderWidthTop = panel.BorderWidthBottom = 2;
        panel.CornerRadiusTopLeft = panel.CornerRadiusTopRight = panel.CornerRadiusBottomLeft = panel.CornerRadiusBottomRight = 8;
        return panel;
    }

    public static StyleBoxFlat PixelPanel(string fill, int padding, string border)
    {
        var surface = Panel(fill, padding, border);
        surface.BorderWidthLeft = surface.BorderWidthRight = surface.BorderWidthTop = surface.BorderWidthBottom = 2;
        surface.CornerRadiusTopLeft = surface.CornerRadiusTopRight = surface.CornerRadiusBottomLeft = surface.CornerRadiusBottomRight = 0;
        surface.AntiAliasing = false;
        return surface;
    }

    private static readonly Dictionary<(string Fill, string Edge, bool Pressed, bool Inlaid), ImageTexture> Frames = new();

    /// <summary>A native nine-slice metal frame: one pixel geometry for every state.</summary>
    public static StyleBoxTexture PixelFrame(string fill, int padding, string edge, bool pressed = false, bool inlaid = false, string? artwork = null)
    {
        if (artwork is not null)
        {
            var image = GD.Load<Texture2D>(artwork)
                ?? throw new System.InvalidOperationException("Missing authored HUD frame: " + artwork);
            var face = new Color(fill);
            var warm = face.R > face.B * 1.15f;
            var value = face.R * .16f + face.G * .67f + face.B * .17f;
            var level = Mathf.Clamp(.66f + value * 1.4f - (pressed ? .1f : 0), .65f, 1.22f);
            var tint = warm ? new Color(1.28f, 1.05f, .73f) : Colors.White;
            return new StyleBoxTexture
            {
                Texture = image, ModulateColor = new Color(tint.R * level, tint.G * level, tint.B * level, face.A),
                TextureMarginLeft = 7, TextureMarginRight = 7,
                TextureMarginTop = 7, TextureMarginBottom = 7,
                ContentMarginLeft = padding, ContentMarginRight = padding,
                ContentMarginTop = padding, ContentMarginBottom = padding
            };
        }
        var key = (fill, edge, pressed, inlaid);
        if (!Frames.TryGetValue(key, out var texture))
        {
            using var image = Image.CreateEmpty(20, 20, false, Image.Format.Rgba8);
            var baseColor = new Color(fill);
            var rim = new Color(edge);
            if (inlaid)
            {
                // Two chamfers, an inset brass wire and one lit edge. Stretch only
                // the flat centre; neither small cards nor large plates blur the corners.
                image.Fill(Colors.Transparent);
                void Cut(int inset, int corner, Color color)
                {
                    for (var y = inset; y < 20 - inset; y++)
                    {
                        var cut = Math.Max(0, corner - Math.Min(y - inset, 19 - inset - y));
                        image.FillRect(new Rect2I(inset + cut, y, 20 - 2 * (inset + cut), 1), color);
                    }
                }
                Cut(0, 4, new Color("#101928"));
                Cut(1, 3, rim);
                Cut(2, 3, new Color("#151f30"));
                Cut(3, 2, baseColor);
                for (var y = 4; y < 16; y++)
                {
                    var cast = .048f - (y - 4) * .008f;
                    var metal = cast > 0 ? baseColor.Lightened(cast) : baseColor.Darkened(-cast * 2.5f);
                    image.FillRect(new Rect2I(4, y, 12, 1), metal);
                }
                image.FillRect(new Rect2I(5, 3, 10, 1), pressed ? baseColor.Darkened(.25f) : baseColor.Lightened(.17f));
                image.FillRect(new Rect2I(5, 16, 10, 1), pressed ? baseColor.Lightened(.13f) : baseColor.Darkened(.24f));
                foreach (var x in new[] { 3, 16 })
                    foreach (var y in new[] { 3, 16 })
                    {
                        image.SetPixel(x, y, rim.Lightened(.47f));
                        image.SetPixel(x + (x == 3 ? 1 : -1), y, rim.Darkened(.13f));
                        image.SetPixel(x, y + (y == 3 ? 1 : -1), rim.Darkened(.36f));
                    }
            }
            else
            {
                image.Fill(new Color("#201c17"));
                image.FillRect(new Rect2I(1, 1, 18, 18), rim.Darkened(.34f));
                image.FillRect(new Rect2I(2, 2, 16, 16), rim);
                image.FillRect(new Rect2I(3, 3, 14, 14), rim.Darkened(.43f));
                image.FillRect(new Rect2I(4, 4, 12, 12), baseColor);
                image.FillRect(new Rect2I(4, 4, 12, 1), pressed ? baseColor.Darkened(.35f) : baseColor.Lightened(.25f));
                image.FillRect(new Rect2I(4, 15, 12, 1), pressed ? baseColor.Lightened(.06f) : baseColor.Darkened(.27f));
                // Chamfer the corners without filtering the hand-drawn metal pixel rim.
                foreach (var x in new[] { 0, 19 })
                    foreach (var y in new[] { 0, 19 })
                        image.SetPixel(x, y, Colors.Transparent);
            }
            texture = ImageTexture.CreateFromImage(image);
            Frames.Add(key, texture);
        }
        return new StyleBoxTexture
        {
            Texture = texture, TextureMarginLeft = 5, TextureMarginRight = 5,
            TextureMarginTop = 5, TextureMarginBottom = 5,
            ContentMarginLeft = padding, ContentMarginRight = padding,
            ContentMarginTop = padding, ContentMarginBottom = padding
        };
    }

    internal static void PartyCard(Button button, TacticalHudPresentation profile, bool selected)
    {
        var (face, hover, rim, inset, edge) = (profile.InlaidChrome, selected) switch
        {
            (true, true) => ("#72532d", "#926737", "#ffd575", "#efc17a", "#efc17a"),
            (true, false) => ("#1c3146", "#375470", "#96a7ac", "#21384d", "#21384d"),
            (false, true) => ("#615036", "#725a34", "#ffd575", "#bb8637", "#e8bd64"),
            (false, false) => ("#423b31", "#514638", "#bba27f", "#302c27", "#514637")
        };
        if (profile.TranslucentFieldChrome)
        {
            PlainButton(button, profile, 5);
            if (selected)
                button.AddThemeStyleboxOverride("normal", FieldVeil("#a7cabb50", 5));
            var cleanCaption = button.GetNode<Panel>("Content/NamePlate");
            cleanCaption.AddThemeStyleboxOverride("panel", FieldVeil("#10181b80", 0));
            cleanCaption.GetNode<Label>("Name").AddThemeColorOverride("font_color", new Color("#f5f3e9"));
            return;
        }
        var inlaid = profile.InlaidChrome;
        var frameFace = face;
        var frameHover = hover;
        button.AddThemeStyleboxOverride("normal", PixelFrame(frameFace, 4, rim, inlaid: inlaid, artwork: profile.FrameArtPath));
        button.AddThemeStyleboxOverride("hover", PixelFrame(frameHover, 4, rim, inlaid: inlaid, artwork: profile.FrameArtPath));
        var pressed = PixelFrame(face, 4, rim, pressed: true, inlaid: inlaid, artwork: profile.FrameArtPath);
        button.AddThemeStyleboxOverride("pressed", pressed);
        button.AddThemeStyleboxOverride("hover_pressed", pressed);
        var namePlate = button.GetNode<Panel>("Content/NamePlate");
        namePlate.AddThemeStyleboxOverride("panel", PixelPanel(inset, 0, edge));
        namePlate.GetNode<Label>("Name").AddThemeColorOverride("font_color", new Color(selected ? "#211b14" : "#f0debd"));
    }

    public static void PixelHealthBar(ProgressBar bar, TacticalHudPresentation profile, bool roster = false)
    {
        var critical = bar.MaxValue > 0 && bar.Value / bar.MaxValue <= .3;
        var color = profile.InlaidChrome
            ? critical ? "#ff906f" : "#70d9b4"
            : critical ? "#c45f45" : "#f2bc41";
        var background = PixelPanel("#151b19", 0, "#151b19");
        background.BorderWidthLeft = background.BorderWidthRight = background.BorderWidthTop = background.BorderWidthBottom = 1;
        var fill = PixelPanel(color, 0, color);
        if (profile.InlaidChrome)
        {
            background.BgColor = background.BorderColor = new Color("#101d2a");
            // Keep the digits on a constant-contrast field above the actual gauge.
            if (roster) fill.ExpandMarginTop = -13;
            fill.BorderColor = new Color(color).Lightened(.36f);
        }
        fill.BorderWidthLeft = fill.BorderWidthRight = fill.BorderWidthTop = fill.BorderWidthBottom = 0;
        if (profile.InlaidChrome) fill.BorderWidthTop = 1;
        bar.AddThemeStyleboxOverride("background", background);
        bar.AddThemeStyleboxOverride("fill", fill);
    }

    internal static void ReadyBadge(Button button, TacticalHudPresentation profile)
    {
        PlainButton(button, profile, 8);
        if (profile.TranslucentFieldChrome) return;
        button.AddThemeStyleboxOverride("normal", PixelFrame("#1e414d", 8, "#7dbaa9", inlaid: true, artwork: profile.FrameArtPath));
        button.AddThemeStyleboxOverride("hover", PixelFrame("#2a5660", 8, "#b8ead7", inlaid: true, artwork: profile.FrameArtPath));
    }

    // Layout surfaces, not artwork: only the dimmer blends over the live scene.
    // Text, icons, focus and input ownership remain independent and fully opaque.
    internal static StyleBoxFlat FieldVeil(string fill, int padding)
    {
        var style = PixelPanel(fill, padding, "#00000000");
        style.BorderWidthTop = style.BorderWidthLeft = style.BorderWidthRight = style.BorderWidthBottom = 0;
        return style;
    }

    public static StyleBoxFlat ReceiptPlate(TacticalHudPresentation profile, int padding) =>
        profile.TranslucentFieldChrome ? FieldVeil("#141920a9", padding)
        : profile.InlaidChrome ? PixelPanel("#182838ee", padding, "#bda477") : PixelPanel("#292820ed", padding, "#9a8462");

    public static Panel SlatePlate(TacticalHudPresentation profile)
    {
        var panel = new Panel { MouseFilter = Control.MouseFilterEnum.Stop };
        if (profile.TranslucentFieldChrome)
        {
            panel.AddThemeStyleboxOverride("panel", FieldVeil("#11191fad", 0));
            return panel;
        }
        if (profile.PixelChrome)
        {
            panel.AddThemeStyleboxOverride("panel", profile.InlaidChrome
                ? PixelFrame("#14293bf7", 0, "#a88c5f", inlaid: true, artwork: profile.FrameArtPath) : PixelFrame("#39342bee", 0, "#b9a286"));
            return panel;
        }
        var surface = CartoonPanel("#263b35e6", 0, "#34483b");
        surface.ShadowColor = new Color("#14231c88");
        surface.ShadowSize = 1;
        surface.ShadowOffset = new Vector2(0, 2);
        panel.AddThemeStyleboxOverride("panel", surface);
        return panel;
    }

    internal static void MountPassBadge(Control title, string asset, bool nativeHud)
    {
        var badge = new TextureRect
        {
            Name = "PassBadge", MouseFilter = Control.MouseFilterEnum.Ignore,
            Position = new(10,4), Size = new(25,54),
            Texture = GD.Load<Texture2D>(asset) ?? throw new System.InvalidOperationException("Missing authored pass badge."),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = nativeHud ? CanvasItem.TextureFilterEnum.Linear : CanvasItem.TextureFilterEnum.Nearest
        };
        title.AddChild(badge);
    }

    internal static void MapOrder(Button button, bool secondary, TacticalHudPresentation profile)
    {
        var ink = secondary ? "#bcdad2" : "#fff0c6";
        var accent = secondary ? "#48877d" : "#c49355";
        button.CustomMinimumSize = new Vector2(0,25);
        button.AddThemeFontSizeOverride("font_size", 13);
        button.AddThemeColorOverride("font_color", new Color(ink));
        if (profile.TranslucentFieldChrome)
        {
            button.CustomMinimumSize = new Vector2(0, 29);
            button.AddThemeFontSizeOverride("font_size", 14);
            PlainButton(button, profile, 6);
            return;
        }
        if (profile.FrameArtPath is not null)
        {
            CampaignUiStyle.FieldAction(button, primary: !secondary, order: true);
            button.AddThemeColorOverride("font_color", new Color(ink));
            return;
        }
        foreach (var (state, face) in new[] {
            ("normal", secondary ? "#1d343e" : "#323f4c"), ("hover","#485e68"),
            ("pressed","#142535"), ("disabled","#1b283b") })
        {
            var surface = PixelPanel(face, 2, accent);
            surface.ContentMarginLeft = 10;
            surface.ContentMarginRight = 5;
            surface.BorderWidthTop = 0;
            surface.BorderWidthLeft = 3;
            surface.BorderWidthBottom = surface.BorderWidthRight = 1;
            surface.BorderColor = new Color(state == "hover" ? "#ffdc89" : accent);
            button.AddThemeStyleboxOverride(state, surface);
        }
    }

    internal static void FieldVeilButton(Button button, int padding, bool prominent = false)
    {
        foreach (var (state, face) in new[] { ("normal", prominent ? "#32665dcd" : "#1b262b84"),
            ("hover", prominent ? "#4c8276e8" : "#3a5058cc"), ("pressed", "#2b5851e6"),
            ("hover_pressed", "#356d62ed"), ("disabled", "#1d272c55") })
            button.AddThemeStyleboxOverride(state, FieldVeil(face, padding));
        // A transient underline is deliberately the only hard edge: keyboard focus.
        var focusCue = FieldVeil("#00000000", 0);
        focusCue.BorderColor = new Color("#c2e4d5");
        focusCue.BorderWidthBottom = 2;
        button.AddThemeStyleboxOverride("focus", focusCue);
    }

    public static void PlainButton(Button button, TacticalHudPresentation profile, int padding = 9, bool prominent = false)
    {
        if (profile.TranslucentFieldChrome)
        {
            FieldVeilButton(button, padding, prominent);
            return;
        }
        var pixel = profile.PixelChrome;
        var palette = profile.InlaidChrome ? new[]
        {
            ("normal", prominent ? "#884634" : "#2b4055", prominent ? "#edc789" : "#8da1ab"),
            ("hover", prominent ? "#ad5b37" : "#3a566b", "#eed3a0"),
            ("pressed", prominent ? "#703429" : "#172c41", "#ebc48a"),
            ("hover_pressed", prominent ? "#703429" : "#223b50", "#ffe5a0"),
            ("disabled", "#243344", "#566473")
        } : pixel ? new[]
        {
            ("normal", prominent ? "#c57823" : "#443d32", prominent ? "#f4cd69" : "#a29b85"),
            ("hover", prominent ? "#e39732" : "#645644", prominent ? "#ffe5a0" : "#d4cbb0"),
            ("pressed", prominent ? "#9f5718" : "#352f26", "#f1c965"),
            ("hover_pressed", prominent ? "#9f5718" : "#352f26", "#f1c965"),
            ("disabled", "#2b302d", "#585e55")
        } : new[]
        {
            ("normal", prominent ? "#9e7438" : "#385b4b", prominent ? "#49391f" : "#253b31"),
            ("hover", prominent ? "#b48b48" : "#537d61", prominent ? "#ebd292" : "#adc58a"),
            ("pressed", prominent ? "#6e5129" : "#294c3d", "#edca77"),
            ("hover_pressed", prominent ? "#6e5129" : "#294c3d", "#edca77"),
            ("disabled", "#34453c", "#293830")
        };
        foreach (var (state, fill, edge) in palette)
        {
            StyleBox surface;
            if (pixel) surface = PixelFrame(fill, padding, edge, state is "pressed" or "hover_pressed", profile.InlaidChrome, profile.FrameArtPath);
            else
            {
                var rounded = CartoonPanel(fill, padding, edge);
                rounded.BorderWidthBottom = state is "pressed" or "hover_pressed" ? 2 : 4;
                surface = rounded;
            }
            surface.ContentMarginTop = 4;
            surface.ContentMarginBottom = 8;
            button.AddThemeStyleboxOverride(state, surface);
        }
        var focus = pixel ? PixelPanel("#00000000", 0, "#ffe1a0") : CartoonPanel("#00000000", 0, "#ffe2a1");
        focus.BorderWidthLeft = focus.BorderWidthRight = focus.BorderWidthTop = focus.BorderWidthBottom = 2;
        button.AddThemeStyleboxOverride("focus", focus);
    }

    public static Theme CreatePlain(TacticalHudPresentation profile)
    {
        var pixel = profile.PixelChrome;
        var theme = Create();
        foreach (var type in new[] { "Label", "Button", "TooltipLabel" })
            theme.SetColor("font_color", type, new Color("#e6e2d3"));
        if (profile.TranslucentFieldChrome)
        {
            theme.DefaultFont = GD.Load<Font>("res://assets/fonts/NotoSansCJKsc-Regular.otf");
            theme.DefaultFontSize = 16;
            theme.SetColor("font_shadow_color", "Label", new Color("#0b1319dc"));
            theme.SetConstant("shadow_offset_y", "Label", 1);
            theme.SetConstant("shadow_outline_size", "Label", 1);
            theme.SetConstant("outline_size", "Label", 0);
            theme.SetConstant("outline_size", "Button", 0);
            theme.SetConstant("line_spacing", "Label", 2);
        }
        theme.SetColor("font_hover_color", "Button", new Color("#faf6e8"));
        theme.SetColor("font_pressed_color", "Button", new Color("#faf6e8"));
        theme.SetStylebox("panel", "TooltipPanel", profile.TranslucentFieldChrome ? FieldVeil("#192329ef", 10)
            : pixel ? PixelFrame("#292e2b", 10, "#8d8875", artwork: profile.FrameArtPath) : CartoonPanel("#223b3b", 10, "#162c2e"));
        theme.SetStylebox("panel", "AcceptDialog", pixel ? PixelFrame("#292e2b", 16, "#8d8875", artwork: profile.FrameArtPath) : CartoonPanel("#223b3b", 16, "#162c2e"));
        var button = new Button();
        PlainButton(button, profile);
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" })
            theme.SetStylebox(state, "Button", button.GetThemeStylebox(state));
        button.Free();
        if (pixel)
        {
            theme.SetStylebox("background", "ProgressBar", PixelPanel("#10191d", 0, "#61757b"));
            theme.SetStylebox("fill", "ProgressBar", PixelPanel("#e8b84e", 0, "#e8b84e"));
        }
        return theme;
    }

    public static Theme Create()
    {
        var theme = new Theme { DefaultFontSize = 15 };
        theme.SetStylebox("panel", "TooltipPanel", Panel("#30291f", 10));
        theme.SetStylebox("panel", "AcceptDialog", Panel("#30291f", 16));
        var windowFrame = Panel("#30291f", 8);
        windowFrame.ExpandMarginTop = 28;
        theme.SetStylebox("embedded_border", "Window", windowFrame);
        theme.SetColor("title_color", "Window", Ink);
        theme.SetColor("font_color", "TooltipLabel", Ink);
        theme.SetFontSize("font_size", "TooltipLabel", 16);
        theme.SetColor("font_color", "Label", Ink);
        theme.SetColor("font_color", "Button", Ink);
        theme.SetColor("font_hover_color", "Button", new Color("#fff5d7"));
        theme.SetColor("font_pressed_color", "Button", new Color("#fff5d7"));
        theme.SetColor("font_disabled_color", "Button", new Color("#747d74"));
        theme.SetStylebox("normal", "Button", Panel("#493b29", 9));
        theme.SetStylebox("hover", "Button", Panel("#655033", 9, "#b4a477"));
        theme.SetStylebox("pressed", "Button", Panel("#78613c", 9, "#d5bb7b"));
        theme.SetStylebox("disabled", "Button", Panel("#29261e", 9, "#484133"));
        var focus = Panel("#00000000", 0, "#f1d89a");
        focus.BorderWidthLeft = focus.BorderWidthRight = focus.BorderWidthTop = focus.BorderWidthBottom = 2;
        theme.SetStylebox("focus", "Button", focus);
        theme.SetStylebox("background", "ProgressBar", Panel("#211d16", 0, "#211d16"));
        theme.SetStylebox("fill", "ProgressBar", Panel("#8b9b64", 0, "#8b9b64"));
        theme.SetStylebox("scroll", "VScrollBar", Panel("#29261e", 3, "#29261e"));
        theme.SetStylebox("grabber", "VScrollBar", Panel("#756344", 3, "#756344"));
        theme.SetStylebox("grabber_highlight", "VScrollBar", Panel("#b59b6a", 3));
        theme.SetStylebox("grabber_pressed", "VScrollBar", Panel("#d5bb7b", 3));
        theme.SetConstant("separation", "VBoxContainer", 6);
        theme.SetConstant("separation", "HBoxContainer", 8);
        return theme;
    }
}

public partial class TacticalOrderBadge : Control
{
    public bool Prominent
    {
        get; init;
    }
    internal BaseButton Source { get; init; } = null!;
    internal BaseButton.DrawMode VisualMode => Source.GetDrawMode();
    internal bool FocusVisible => !Source.Disabled && Source.HasFocus();
    internal Color SurfaceColor => new(VisualMode switch
    {
        BaseButton.DrawMode.Disabled => "#302d25",
        BaseButton.DrawMode.Pressed or BaseButton.DrawMode.HoverPressed => "#383625",
        BaseButton.DrawMode.Hover => "#716344",
        _ => Prominent ? "#5c633a" : "#474637"
    });
    public override void _Ready() => Resized += QueueRedraw;
    public override void _Draw()
    {
        var w = Size.X;
        var h = Size.Y;
        var edge = new Vector2[] { new(7, 1), new(w - 7, 1), new(w - 1, 7), new(w - 3, h - 9), new(w * .5f, h - 1), new(3, h - 9), new(1, 7) };
        var disabled = VisualMode == BaseButton.DrawMode.Disabled;
        var pressed = VisualMode is BaseButton.DrawMode.Pressed or BaseButton.DrawMode.HoverPressed;
        DrawColoredPolygon(edge, SurfaceColor);
        DrawPolyline(edge.Append(edge[0]).ToArray(), new Color(disabled ? "#58503c" : pressed ? "#d4b878" : "#b59a62"), 2, true);
        DrawLine(new(10, 5), new(w - 10, 5), new Color(disabled ? "#494434" : pressed ? "#242218" : "#d4b878"), 1, true);
        if (FocusVisible)
        {
            var focus = edge.Select(point => new Vector2(Mathf.Lerp(point.X, w * .5f, .1f), Mathf.Lerp(point.Y, h * .5f, .17f))).ToArray();
            DrawPolyline(focus.Append(focus[0]).ToArray(), TacticalHudStyle.Ink, 1, true);
        }
    }
}
