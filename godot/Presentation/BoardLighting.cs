#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

namespace Empire.Presentation;

/// <summary>Unpositioned source scenery pieces. The caller owns board depth and lifetime.</summary>
public sealed record FieldLighting(Node2D Hearths, Sprite2D Sunlight);

/// <summary>Procedural presentation from candidate-01-map-scene.ts, without world-light simulation.</summary>
public static class BoardLighting
{
    internal sealed record Pool(Vector2 Centre, float Size, float Strength);

    public static FieldLighting CreateField(Vector2I mapSize, IReadOnlyList<string> tiles,
        WorldMaterialsManifest materials, Texture2D? playableShape = null)
    {
        var pools = Pools(mapSize, tiles, materials);
        var hearths = new Node2D { Name = "SourceHearthLights" };
        Sprite2D? sunlight = null;
        try
        {
            // Hearth pieces are not playable-shape clipped in the original source.
            foreach (var pool in pools)
            {
                var span = pool.Size * 32;
                var body = $"<defs><radialGradient id=\"hearth\" cx=\".5\" cy=\".5\" r=\".5\"><stop offset=\"0\" stop-color=\"#ffcf85\" stop-opacity=\"{F(pool.Strength)}\"/><stop offset=\".45\" stop-color=\"#ffb75f\" stop-opacity=\"{(pool.Strength * .42f).ToString("F3", CultureInfo.InvariantCulture)}\"/><stop offset=\"1\" stop-color=\"#ff9d3a\" stop-opacity=\"0\"/></radialGradient></defs><rect width=\"{F(span)}\" height=\"{F(span)}\" fill=\"url(#hearth)\"/>";
                var sprite = Svg(body, new Vector2(span, span), "Hearth");
                // Source toFixed(1) belongs to the authored placement, not to raster density.
                sprite.Position = new Vector2(RoundTenth(pool.Centre.X - span / 2), RoundTenth(pool.Centre.Y - span / 2));
                hearths.AddChild(sprite);
            }
            var size = new Vector2(mapSize.X * 32, mapSize.Y * 32);
            sunlight = Svg(SunlightMarkup(size), size, "SourceFieldSunlight");
            if (playableShape is not null)
                GroundClipper.Apply(sunlight, playableShape, size);
            return new(hearths, sunlight);
        }
        catch { hearths.Free(); sunlight?.Free(); throw; }
    }

    /// <summary>Position is relative to the sprite-local foot (16,31), not the board cell origin or image bounds.</summary>
    public static Sprite2D CreateUnitContact()
    {
        var contact = UnitContact();
        using (contact.Image)
        {
            var sprite = OwnedProceduralSprite.Create(contact.Image);
            sprite.Name = "SourceUnitContact";
            sprite.Centered = false;
            sprite.ShowBehindParent = true;
            sprite.Position = contact.Origin;
            sprite.Scale = Vector2.One / contact.Density;
            sprite.TextureFilter = CanvasItem.TextureFilterEnum.Linear;
            return sprite;
        }
    }

    private static LayerFilterComposition.Raster UnitContact(bool painted = false)
    {
        // Ground-only ambient contact: a figure silhouette shadow would read as a cutout.
        if (painted)
        {
            // Graphic 2D contact, without a projected painterly silhouette.
            var oval = ShadowRaster.Ellipse(new Vector2(14.5f, 5.2f), new Color("#182833"), .48f, .8f, 2);
            return new(oval.Image, new Vector2(0, -1.5f) - oval.Centre / 2, 2);
        }
        var contact = ShadowRaster.Ellipse(new Vector2(10.5f, 3.5f), new Color("#393426"), .42f, 1.1f, 2);
        return new(contact.Image, new Vector2(0, -1.8f) - contact.Centre / 2, 2);
    }

    internal static LayerFilterComposition.Raster UnitBody(Color team, bool painted = false)
    {
        var contact = UnitContact(painted);
        using var ring = new Image();
        // The source body is an unclipped group. Its ring extends below the 32px
        // tile, so the raster canvas must contain the stroke, not clip it at y=32.
        var error = ring.LoadSvgFromString($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"32\" height=\"36\"><ellipse cx=\"16\" cy=\"29.5\" rx=\"11\" ry=\"2.25\" fill=\"none\" stroke=\"#{team.ToHtml(false)}\" stroke-width=\"1.45\" opacity=\"{(painted ? ".58" : ".72")}\"/></svg>", 2);
        if (error != Error.Ok)
        {
            contact.Image.Dispose();
            throw new InvalidOperationException($"Source team ring SVG failed: {error}");
        }
        using (contact.Image)
            return LayerFilterComposition.Compose(new[] {
                new LayerFilterComposition.Layer(contact.Image, new(contact.Origin, new Vector2(contact.Image.GetWidth(), contact.Image.GetHeight()) / contact.Density)),
                new LayerFilterComposition.Layer(ring, new(new Vector2(-16, -31), new Vector2(32, 36))),
            }, 2);
    }

    public static Sprite2D CreateStructureContact(Vector2 frameSize, float presentationScale, ShadowCache? cache = null)
    {
        if (!frameSize.IsFinite() || frameSize.X <= 0 || frameSize.Y <= 0 || !float.IsFinite(presentationScale) || presentationScale <= 0)
            throw new ArgumentOutOfRangeException(nameof(frameSize));
        return CreateGroundContact(frameSize * presentationScale * new Vector2(.32f, .055f), cache);
    }

    /// <summary>Compact graphic contact, baked with the ground before standing objects.</summary>
    internal static Node2D CartoonSceneryContact(Sprite2D sprite, Vector2 logicalFoot, ShadowCache cache)
    {
        // Read the actual lower silhouette, not the roof/canopy width.
        // Artwork stays authoritative for contact while the canonical board
        // still owns the foot/depth and all selection geometry.
        using var frame = SpriteShadows.ReadFrame(sprite.Texture);
        var width = frame.GetWidth();
        var height = frame.GetHeight();
        var bottom = height - 1;
        bool VisibleRow(int y)
        {
            for (var x = 0; x < width; x++)
                if (frame.GetPixel(x, y).A > .45f)
                    return true;
            return false;
        }
        while (bottom > 0 && !VisibleRow(bottom))
            bottom--;
        var left = width - 1;
        var right = 0;
        for (var y = Math.Max(0, bottom - Math.Max(3, height / 8)); y <= bottom; y++)
            for (var x = 0; x < width; x++)
                if (frame.GetPixel(x, y).A > .45f)
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                }
        var scale = sprite.Scale.Abs();
        var contactSpan = Math.Max(1f, (right - left + 1) * scale.X);
        var centreX = (left + right + 1) / 2f;
        if (sprite.FlipH)
            centreX = width - centreX;
        var offset = (sprite.GetRect().Position.X + centreX) * scale.X;
        var radii = new Vector2(Mathf.Clamp(contactSpan * .56f, 3, 52),
            Mathf.Clamp(contactSpan * .19f, 2, 16)).Round();
        var contact = CreateGroundContact(radii, cache, painted: true);
        var centre = logicalFoot + new Vector2(offset + 1, -3);
        contact.Position += centre;
        var site = sprite.GetMeta("environment_cell", "").AsString();
        var structure = site is "cartoon-cottage" or "cartoon-watchtower" or "cartoon-market" or "cartoon-workshop" or "cartoon-farmhouse" or "cartoon-hamlet-shop" or "cartoon-hamlet-inn" or "cartoon-court-market" or "cartoon-court-outpost" or "cartoon-court-desk";
        var tree = site is "cartoon-great-tree" or "cartoon-oak" or "cartoon-pines" or "cartoon-autumn-tree" or "cartoon-court-oak-wide" or "cartoon-court-birch" or "cartoon-court-spruce";
        if (!structure && !tree)
            return contact;
        // The broad ambient footprint belongs to the standing object; paths
        // and clearings alone own soil materials. No second hard-edged decal.
        var group = new Node2D { Name = "CartoonAmbientContact" };
        var footprint = new Vector2(Mathf.Clamp(width * scale.X * .34f, 12, 60),
            Mathf.Clamp(height * scale.Y * .12f, 6, 22)).Round();
        if (structure)
        {
            // Warm reflected light at the doorway belongs to the same ground
            // contact as the structure; the projection applies it to the soil.
            var intensity = site is "cartoon-workshop" or "cartoon-market" ? .28f : .16f;
            var glow = new GradientTexture2D
            {
                Width = 128, Height = 128, Fill = GradientTexture2D.FillEnum.Radial,
                FillFrom = new(.5f, .5f), FillTo = new(1f, .5f),
                Gradient = new Gradient
                {
                    Offsets = [0f, .45f, 1f],
                    Colors = [new Color(1f, .54f, .22f, intensity),
                        new Color(1f, .47f, .14f, intensity * .36f), new Color(1f, .47f, .14f, 0)]
                }
            };
            var light = new Sprite2D
            {
                Name = "DoorwayBounce", Texture = glow,
                Position = centre + new Vector2(4, 7),
                Scale = footprint * new Vector2(2.2f, 3.6f) / 128f,
                Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add }
            };
            group.AddChild(light);
        }
        var ambient = CreateGroundContact(footprint, cache, painted: true);
        ambient.Position += centre + new Vector2(-3, -5);
        ambient.Modulate = new Color(1, 1, 1, .48f);
        group.AddChild(ambient);
        contact.ShowBehindParent = false;
        group.AddChild(contact);
        return group;
    }

    internal static Sprite2D CreateCourtGlow(Sprite2D source, Color intensity, Vector2 localFraction, Vector2 extent)
    {
        var rect = source.GetRect();
        var glow = new GradientTexture2D
        {
            Width = 128, Height = 128, Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new(.5f, .5f), FillTo = new(1f, .5f),
            Gradient = new Gradient
            {
                Offsets = [0f, .38f, 1f],
                Colors = [intensity, new Color(intensity, intensity.A * .34f), new Color(intensity, 0)]
            }
        };
        return new Sprite2D
        {
            Name = "PaintedSourceGlow", Texture = glow,
            Position = rect.Position + rect.Size * localFraction,
            Scale = extent / 128f / source.Scale.Abs(),
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
            ZAsRelative = false, ZIndex = 2900
        };
    }

    public static Sprite2D CreateGroundContact(Vector2 radii, ShadowCache? cache = null, bool painted = false)
    {
        if (!radii.IsFinite() || radii.X <= 0 || radii.Y <= 0)
            throw new ArgumentOutOfRangeException(nameof(radii));
        LayerFilterComposition.Raster Raster()
        {
            var image = ShadowRaster.Ellipse(radii, new Color(painted ? "#1b2833" : "#28231f"), painted ? .40f : .22f, painted ? 2.2f : 0, 2);
            return new(image.Image, -image.Centre / 2, 2);
        }
        Sprite2D sprite;
        if (cache is not null)
        {
            var frame = cache.Get(("ground-contact", radii, painted), Raster);
            sprite = new Sprite2D { Texture = frame.Texture, Position = frame.Origin, Scale = Vector2.One / frame.Density };
        }
        else
        {
            var raster = Raster();
            using (raster.Image)
                sprite = OwnedProceduralSprite.Create(raster.Image);
            sprite.Position = raster.Origin;
            sprite.Scale = Vector2.One / raster.Density;
        }
        sprite.Name = "SourceStructureContact";
        sprite.Centered = false;
        sprite.ShowBehindParent = true;
        sprite.TextureFilter = CanvasItem.TextureFilterEnum.Linear;
        return sprite;
    }

    internal static IReadOnlyList<Pool> Pools(Vector2I size, IReadOnlyList<string> tiles, WorldMaterialsManifest materials)
    {
        if (size.X <= 0 || size.Y <= 0 || tiles.Count != checked(size.X * size.Y))
            throw new ArgumentException("Lighting requires the complete canonical tile projection.");
        if (!materials.GroundTagFamilies.TryGetValue("settlement", out var settlement))
            throw new InvalidOperationException("Settlement tag family is absent from the material export.");
        var pools = new List<Pool>();
        for (var y = 0; y < size.Y; y++)
            for (var x = 0; x < size.X; x++)
            {
                var id = tiles[y * size.X + x];
                if (!materials.TerrainTags.TryGetValue(id, out var tags))
                    throw new InvalidOperationException($"Terrain tags are absent for {id}.");
                var living = tags.Intersect(settlement, StringComparer.Ordinal).Any();
                var bridgeHead = id == "bridge" && (y == 0 || tiles[(y - 1) * size.X + x] != "bridge");
                if (living || bridgeHead)
                    pools.Add(new(new Vector2((x + .5f) * 32, (y + .62f) * 32), living ? 3 : 2, living ? .26f : .18f));
            }
        return pools;
    }

    internal static string SunlightMarkup(Vector2 size) =>
        $"<defs><linearGradient id=\"sun\" x1=\".12\" y1=\"0\" x2=\".72\" y2=\"1\"><stop offset=\"0\" stop-color=\"#ffeec2\" stop-opacity=\".125\"/><stop offset=\".42\" stop-color=\"#ffdea4\" stop-opacity=\".055\"/><stop offset=\"1\" stop-color=\"#9dc0dd\" stop-opacity=\".045\"/></linearGradient><radialGradient id=\"hot\" cx=\".3\" cy=\".08\" r=\".72\"><stop offset=\"0\" stop-color=\"#fff6da\" stop-opacity=\".16\"/><stop offset=\".55\" stop-color=\"#fff6da\" stop-opacity=\".045\"/><stop offset=\"1\" stop-color=\"#fff6da\" stop-opacity=\"0\"/></radialGradient></defs><rect width=\"{F(size.X)}\" height=\"{F(size.Y)}\" fill=\"url(#sun)\"/><rect width=\"{F(size.X)}\" height=\"{F(size.Y)}\" fill=\"url(#hot)\"/>";

    private static Sprite2D Svg(string body, Vector2 size, string name)
    {
        using var image = new Image();
        var error = image.LoadSvgFromString($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(size.X)}\" height=\"{F(size.Y)}\" viewBox=\"0 0 {F(size.X)} {F(size.Y)}\">{body}</svg>", 2);
        if (error != Error.Ok)
            throw new InvalidOperationException($"Source lighting SVG failed: {error}");
        var sprite = OwnedProceduralSprite.Create(image);
        sprite.Name = name;
        sprite.Centered = false;
        sprite.Scale = Vector2.One / 2;
        sprite.TextureFilter = CanvasItem.TextureFilterEnum.Linear;
        return sprite;
    }

    private static float RoundTenth(float value) => (float)Math.Round(value, 1, MidpointRounding.AwayFromZero);
    private static string F(float value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}
